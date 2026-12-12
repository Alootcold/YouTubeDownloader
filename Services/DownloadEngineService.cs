using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public class DownloadEngineService
{
    private static readonly Lazy<DownloadEngineService> _instance = new(() => new DownloadEngineService());
    public static DownloadEngineService Instance => _instance.Value;

    private readonly HttpClient _httpClient;
    private readonly string _enginesFolder;
    private readonly string _bundledFolder;
    private readonly string _settingsFile;
    private readonly SemaphoreSlim _updateGate = new(1, 1);

    public event EventHandler<EngineUpdateEventArgs>? EngineUpdateStarted;
    public event EventHandler<EngineUpdateEventArgs>? EngineUpdateCompleted;
    public event EventHandler<EngineUpdateEventArgs>? EngineUpdateFailed;

    private DownloadEngineService()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        try
        {
            _enginesFolder = Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "Engines");
        }
        catch
        {
            _enginesFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Engines");
        }
        _settingsFile = Path.Combine(_enginesFolder, "settings.json");

        // ffmpeg / ffprobe / deno 随应用打包，放在安装目录的 BundledEngines 下。
        // MSIX 部署时 AppContext.BaseDirectory 指向安装目录；未打包调试时指向 bin 输出目录。
        _bundledFolder = Path.Combine(AppContext.BaseDirectory, "BundledEngines");

        EnsureEnginesFolder();
        CleanupLeftovers();
    }

    private void EnsureEnginesFolder()
    {
        if (!Directory.Exists(_enginesFolder))
        {
            Directory.CreateDirectory(_enginesFolder);
        }
    }

    /// <summary>清理上次更新失败留下的暂存文件与已换出的旧版本。</summary>
    private void CleanupLeftovers()
    {
        try
        {
            var targets = new[]
            {
                GetEnginePath(EngineType.YtDlp),
                GetEnginePath(EngineType.Ffmpeg),
                GetEnginePath(EngineType.Deno)
            };

            foreach (var file in Directory.EnumerateFiles(_enginesFolder))
            {
                var name = Path.GetFileName(file);

                // 暂存文件一律可以清掉
                if (name.EndsWith(".new", StringComparison.OrdinalIgnoreCase))
                {
                    SafeDelete(file);
                    continue;
                }

                // 备份文件只有在正式引擎还在时才可删除，
                // 否则它就是引擎的唯一副本，删掉会导致应用完全无法下载
                if (!name.EndsWith(".old", StringComparison.OrdinalIgnoreCase))
                    continue;

                var belongsToExisting = targets.Any(t =>
                    file.StartsWith(t, StringComparison.OrdinalIgnoreCase) && File.Exists(t));

                if (belongsToExisting)
                {
                    SafeDelete(file);
                }
            }
        }
        catch
        {
        }
    }

    /// <summary>ffmpeg / deno 为应用内置固定版本；yt-dlp 仍从网络更新到用户目录。</summary>
    public static bool IsBundled(EngineType type) => type is EngineType.Ffmpeg or EngineType.Deno;

    public string GetEnginePath(EngineType type)
    {
        var fileName = type switch
        {
            EngineType.YtDlp => "yt-dlp.exe",
            EngineType.Ffmpeg => "ffmpeg.exe",
            EngineType.Deno => "deno.exe",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        return IsBundled(type)
            ? Path.Combine(_bundledFolder, fileName)
            : Path.Combine(_enginesFolder, fileName);
    }

    public bool IsEngineInstalled(EngineType type)
    {
        var path = GetEnginePath(type);
        return File.Exists(path);
    }

    /// <summary>ffprobe 随 ffmpeg 一起内置，用于读取媒体信息。</summary>
    public string GetFfprobePath() => Path.Combine(_bundledFolder, "ffprobe.exe");

    public bool IsFfprobeInstalled() => File.Exists(GetFfprobePath());

    public async Task<string?> GetEngineVersionAsync(EngineType type)
    {
        var path = GetEnginePath(type);
        if (!File.Exists(path))
            return null;

        Process? process = null;
        try
        {
            var args = type switch
            {
                EngineType.YtDlp => "--version",
                EngineType.Ffmpeg => "-version",
                EngineType.Deno => "--version",
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };

            var psi = new ProcessStartInfo
            {
                FileName = path,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            process = new Process { StartInfo = psi };
            process.Start();

            // 必须并发读取 stdout / stderr，否则管道写满时进程会卡死并一直占着引擎文件
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            // yt-dlp.exe 是 PyInstaller 单文件，首次运行需要解压自身，超时给足
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                // 进程退出与两个输出流必须一起等待。
                // 只等进程退出的话，管道里的数据可能尚未被读走，
                // 在 WinUI 的 UI 线程上会拿到空输出（表现为"装了却显示未知版本"）。
                await Task.WhenAll(
                    process.WaitForExitAsync(timeout.Token),
                    outputTask,
                    errorTask);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                return null;
            }

            var output = await outputTask;

            if (string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            return output.Trim().Split('\n')[0].Trim();
        }
        catch
        {
            return null;
        }
        finally
        {
            process?.Dispose();
        }
    }

    public async Task<bool> UpdateEngineAsync(EngineType type, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        // ffmpeg / deno 随应用内置，固定版本，不需要也不允许网络更新
        if (IsBundled(type))
        {
            progress?.Report(100);
            return IsEngineInstalled(type);
        }

        var engineInfo = type switch
        {
            EngineType.YtDlp => EngineInfo.GetYtDlpInfo(),
            EngineType.Ffmpeg => EngineInfo.GetFfmpegInfo(),
            EngineType.Deno => EngineInfo.GetDenoInfo(),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };

        EngineUpdateStarted?.Invoke(this, new EngineUpdateEventArgs(type, engineInfo.Name));

        await _updateGate.WaitAsync(cancellationToken);
        try
        {
            var stagedFiles = type == EngineType.YtDlp
                ? await DownloadStandaloneEngineAsync(engineInfo, progress, cancellationToken)
                : await DownloadArchiveEngineAsync(type, engineInfo, progress, cancellationToken);

            foreach (var file in stagedFiles)
            {
                await ReplaceFileAsync(file.TargetPath, file.StagedPath, cancellationToken);
            }

            var version = await GetEngineVersionAsync(type);
            await SaveEngineVersionAsync(type, version ?? "unknown");

            // 替换完成后必须确认引擎真的就位，否则会出现"提示已更新但实际没装上"
            if (!IsEngineInstalled(type))
            {
                EngineUpdateFailed?.Invoke(this, new EngineUpdateEventArgs(
                    type, engineInfo.Name, "引擎文件未能就位，请检查安装目录权限后重试"));
                return false;
            }

            EngineUpdateCompleted?.Invoke(this, new EngineUpdateEventArgs(type, engineInfo.Name, version));
            return true;
        }
        catch (OperationCanceledException)
        {
            // 用户取消更新，不作为失败上报
            return false;
        }
        catch (Exception ex)
        {
            EngineUpdateFailed?.Invoke(this, new EngineUpdateEventArgs(type, engineInfo.Name, errorMessage: ex.Message));
            return false;
        }
        finally
        {
            _updateGate.Release();
        }
    }

    /// <summary>单文件引擎（yt-dlp）：下载到 .new 暂存文件，不直接覆盖运行中的引擎。</summary>
    private async Task<List<StagedFile>> DownloadStandaloneEngineAsync(EngineInfo info, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        var targetPath = GetEnginePath(info.Type);
        var stagedPath = targetPath + ".new";
        await DownloadFileAsync(info.DownloadUrl, stagedPath, progress, cancellationToken);

        var size = new FileInfo(stagedPath).Length;
        if (size < 1024 * 1024)
        {
            SafeDelete(stagedPath);
            throw new IOException($"{info.Name} 下载内容不完整（仅 {size} 字节），请检查网络后重试。");
        }

        return new List<StagedFile> { new(targetPath, stagedPath) };
    }

    /// <summary>压缩包引擎（ffmpeg / deno）：下载 zip → 解压 → 取出可执行文件到 .new 暂存文件。</summary>
    private async Task<List<StagedFile>> DownloadArchiveEngineAsync(EngineType type, EngineInfo info, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        var zipPath = Path.Combine(_enginesFolder, Path.GetFileName(info.DownloadUrl));
        var extractDir = Path.Combine(_enginesFolder, $"extract-{type.ToString().ToLowerInvariant()}-temp");

        await DownloadFileAsync(info.DownloadUrl, zipPath, progress, cancellationToken);

        try
        {
            SafeDeleteDir(extractDir);
            Directory.CreateDirectory(extractDir);

            await Task.Run(() => System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, extractDir), cancellationToken);

            // ffmpeg 包内同时带有 ffprobe，一并取出供媒体信息工具使用
            var wantedFiles = type == EngineType.Ffmpeg
                ? new[] { "ffmpeg.exe", "ffprobe.exe" }
                : new[] { "deno.exe" };

            var staged = new List<StagedFile>();
            foreach (var exeName in wantedFiles)
            {
                var candidates = Directory.GetFiles(extractDir, exeName, SearchOption.AllDirectories);
                if (candidates.Length == 0)
                {
                    // ffprobe 缺失只影响媒体信息功能，不应让整个 ffmpeg 更新失败
                    if (exeName == "ffprobe.exe")
                        continue;

                    throw new IOException($"压缩包中未找到 {exeName}，下载的包可能已损坏。");
                }

                var targetPath = Path.Combine(_enginesFolder, exeName);
                var stagedPath = targetPath + ".new";
                File.Copy(candidates[0], stagedPath, true);

                var size = new FileInfo(stagedPath).Length;
                if (size < 1024 * 1024)
                {
                    SafeDelete(stagedPath);
                    throw new IOException($"{info.Name} 解压后的文件不完整（仅 {size} 字节），请重试。");
                }

                staged.Add(new StagedFile(targetPath, stagedPath));
            }

            return staged;
        }
        finally
        {
            SafeDelete(zipPath);
            SafeDeleteDir(extractDir);
        }
    }

    /// <summary>
    /// 用「重命名换出 → 移入」的方式替换引擎文件。
    /// Windows 允许重命名正在运行的 exe（但不允许覆盖），因此即使有下载任务在跑也能更新成功。
    /// </summary>
    private async Task ReplaceFileAsync(string targetPath, string stagedPath, CancellationToken cancellationToken)
    {
        const int maxAttempts = 5;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 每次用不同的备份名，避免上一次遗留的 .old 仍被占用时冲突
            var backupPath = $"{targetPath}.{DateTime.Now:yyyyMMddHHmmssfff}.old";

            try
            {
                if (File.Exists(targetPath))
                {
                    File.Move(targetPath, backupPath);

                    try
                    {
                        File.Move(stagedPath, targetPath);
                    }
                    catch
                    {
                        // 新文件放不进去就把旧文件放回原位，避免引擎丢失
                        TryRestore(backupPath, targetPath);
                        throw;
                    }

                    // 旧文件若仍被进程占用则删除失败，留到下次启动时清理
                    SafeDelete(backupPath);
                }
                else
                {
                    File.Move(stagedPath, targetPath);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= maxAttempts)
                {
                    SafeDelete(stagedPath);
                    throw new IOException(
                        $"无法替换 {Path.GetFileName(targetPath)}：文件被其他程序占用，请停止正在进行的下载或关闭相关程序后重试。",
                        ex);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(300 * attempt), cancellationToken);
            }
        }
    }

    private static void TryRestore(string backupPath, string targetPath)
    {
        try
        {
            if (File.Exists(backupPath) && !File.Exists(targetPath))
            {
                File.Move(backupPath, targetPath);
            }
        }
        catch
        {
        }
    }

    private async Task DownloadFileAsync(string url, string destination, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var contentType = response.Content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrEmpty(contentType) && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("下载返回的是网页内容而非文件，通常是网络被拦截或需要代理，请检查网络后重试。");
        }

        var totalBytes = response.Content.Headers.ContentLength ?? -1;
        var buffer = new byte[8192];
        var totalRead = 0L;

        await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var fileStream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await contentStream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
                break;

            await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            totalRead += read;

            if (totalBytes > 0)
            {
                var percent = (int)((totalRead * 100) / totalBytes);
                progress?.Report(percent);
            }
        }
    }

    private async Task SaveEngineVersionAsync(EngineType type, string version)
    {
        var settings = await LoadSettingsAsync();
        switch (type)
        {
            case EngineType.YtDlp:
                settings.YtDlpVersion = version;
                break;
            case EngineType.Ffmpeg:
                settings.FfmpegVersion = version;
                break;
            case EngineType.Deno:
                settings.DenoVersion = version;
                break;
        }
        await SaveSettingsAsync(settings);
    }

    public async Task<AppSettings> LoadSettingsAsync()
    {
        if (!File.Exists(_settingsFile))
            return new AppSettings();

        var json = await File.ReadAllTextAsync(_settingsFile);
        return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
    }

    public async Task SaveSettingsAsync(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_settingsFile, json);
    }

    public async Task EnsureEnginesInstalledAsync()
    {
        // 只需确保 yt-dlp；ffmpeg / deno 已随应用内置
        if (!IsEngineInstalled(EngineType.YtDlp))
        {
            await UpdateEngineAsync(EngineType.YtDlp);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch
        {
        }
    }

    private static void SafeDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    private static void SafeDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
        catch
        {
        }
    }
}

/// <summary>暂存的引擎文件及其最终目标路径。</summary>
public record StagedFile(string TargetPath, string StagedPath);

public class EngineUpdateEventArgs : EventArgs
{    public EngineType EngineType { get; }
    public string EngineName { get; }
    public string? Version { get; }
    public string? ErrorMessage { get; }
    public bool IsSuccess => string.IsNullOrEmpty(ErrorMessage);

    public EngineUpdateEventArgs(EngineType type, string name, string? version = null, string? errorMessage = null)
    {
        EngineType = type;
        EngineName = name;
        Version = version;
        ErrorMessage = errorMessage;
    }
}
