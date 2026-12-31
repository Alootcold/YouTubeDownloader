using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public class YouTubeService
{
    private static readonly Lazy<YouTubeService> _instance = new(() => new YouTubeService());
    public static YouTubeService Instance => _instance.Value;

    /// <summary>正在运行的下载，按任务 ID 索引，供取消操作定位进程。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, RunningTask> _runningTasks = new();

    private readonly DownloadEngineService _engineService;
    private readonly CookieService _cookieService;

    public event EventHandler<DownloadProgressEventArgs>? DownloadProgress;
    public event EventHandler<DownloadCompletedEventArgs>? DownloadCompleted;

    private YouTubeService()
    {
        _engineService = DownloadEngineService.Instance;
        _cookieService = CookieService.Instance;
    }

    /// <summary>
    /// 生成 yt-dlp 的公共参数：JS 运行时 + 登录 Cookies。
    ///
    /// JS 运行时：yt-dlp 需要它来解 YouTube 的签名挑战（n 参数）。应用内置了 deno，
    /// 但它不在系统 PATH 上，yt-dlp 自己找不到，必须用 --js-runtimes 明确指出路径。
    /// 缺了这一步，yt-dlp 会退回无 JS 运行时的降级路径，YouTube 侧随即返回
    /// "Sign in to confirm you're not a bot" 的校验页，解析与下载都会失败。
    ///
    /// 登录 Cookies：用户导入后一并带上；未导入时不传该参数，走匿名解析。
    /// </summary>
    private string BuildCommonArgs()
    {
        var denoPath = _engineService.GetEnginePath(EngineType.Deno);
        string jsArg = File.Exists(denoPath) ? $"--js-runtimes \"deno:{denoPath}\" " : string.Empty;

        return jsArg + _cookieService.GetCookiesArg();
    }

    public async Task<VideoInfo?> GetVideoInfoAsync(string url, CancellationToken cancellationToken = default)
    {
        var ytDlpPath = _engineService.GetEnginePath(EngineType.YtDlp);
        if (!File.Exists(ytDlpPath))
        {
            throw new FileNotFoundException("yt-dlp引擎未安装，请先更新下载引擎。");
        }

        var normalizedUrl = NormalizeYouTubeUrl(url);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ytDlpPath,
                Arguments = $"{BuildCommonArgs()}--dump-json --no-playlist \"{normalizedUrl}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = new Process { StartInfo = psi };

            var outputBuilder = new System.Text.StringBuilder();
            var errorBuilder = new System.Text.StringBuilder();

            process.OutputDataReceived += (s, e) =>
            {
                if (e.Data != null)
                    outputBuilder.AppendLine(e.Data);
            };
            process.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null)
                    errorBuilder.AppendLine(e.Data);
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            bool completed;
            try
            {
                // 启用 deno 后，yt-dlp 还要跑一次 JS 签名挑战，耗时比原来长，留足余量
                completed = await Task.Run(() => process.WaitForExit(60000), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // 取消时结束进程并等待退出，否则引擎文件会被占用
                TryKill(process);
                throw;
            }

            if (!completed)
            {
                TryKill(process);
                throw new Exception("获取视频信息超时，请稍后重试。");
            }

            var output = outputBuilder.ToString().Trim();
            var error = errorBuilder.ToString().Trim();

            if (process.ExitCode != 0)
            {
                throw new Exception($"获取视频信息失败 (ExitCode: {process.ExitCode}): {error}");
            }

            if (string.IsNullOrWhiteSpace(output))
            {
                throw new Exception("获取视频信息失败: yt-dlp 未返回任何数据");
            }

            return ParseVideoInfo(output);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[YouTubeService] GetVideoInfoAsync 错误: {ex.Message}");
            throw;
        }
    }

    private string NormalizeYouTubeUrl(string url)
    {
        if (string.IsNullOrEmpty(url))
            return url;

        url = url.Trim();

        if (url.Contains("youtu.be/"))
        {
            var videoIdMatch = Regex.Match(url, @"youtu\.be/([a-zA-Z0-9_-]+)");
            if (videoIdMatch.Success)
            {
                var videoId = videoIdMatch.Groups[1].Value;
                url = $"https://www.youtube.com/watch?v={videoId}";
            }
        }

        url = Regex.Replace(url, @"[?&]list=[^&]*", "");

        return url;
    }

    private VideoInfo? ParseVideoInfo(string jsonOutput)
    {
        try
        {
            jsonOutput = jsonOutput.Trim();

            var firstLine = jsonOutput.Split('\n')[0].Trim();

            using var doc = JsonDocument.Parse(firstLine);
            var root = doc.RootElement;

            var videoInfo = new VideoInfo
            {
                VideoId = GetStringProperty(root, "id"),
                Title = GetStringProperty(root, "title"),
                ThumbnailUrl = GetStringProperty(root, "thumbnail"),
                Duration = GetStringProperty(root, "duration_string"),
                DurationSeconds = GetIntProperty(root, "duration"),
                Uploader = GetStringProperty(root, "uploader"),
                UploadDate = GetStringProperty(root, "upload_date"),
                Description = GetStringProperty(root, "description"),
                ViewCount = GetLongProperty(root, "view_count")
            };

            if (root.TryGetProperty("formats", out var formats))
            {
                foreach (var format in formats.EnumerateArray())
                {
                    var videoFormat = new VideoFormat
                    {
                        FormatId = GetStringProperty(format, "format_id"),
                        Extension = GetStringProperty(format, "ext"),
                        Resolution = GetStringProperty(format, "resolution"),
                        FileSize = GetLongProperty(format, "filesize"),
                        FormatNote = GetStringProperty(format, "format_note")
                    };
                    videoInfo.AvailableFormats.Add(videoFormat);
                }
            }

            var qualities = new HashSet<string>();
            if (root.TryGetProperty("formats", out var fmts))
            {
                foreach (var fmt in fmts.EnumerateArray())
                {
                    var height = GetIntProperty(fmt, "height");
                    if (height > 0)
                    {
                        qualities.Add($"{height}p");
                    }
                }
            }
            videoInfo.AvailableQualities = qualities.OrderByDescending(q => int.Parse(q.TrimEnd('p'))).ToList();

            return videoInfo;
        }
        catch (Exception ex)
        {
            throw new Exception($"解析视频信息失败: {ex.Message}");
        }
    }

    private static string GetStringProperty(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind != JsonValueKind.Null)
        {
            return prop.GetString() ?? "";
        }
        return "";
    }

    private static int GetIntProperty(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            return prop.GetInt32();
        }
        return 0;
    }

    private static long GetLongProperty(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number)
        {
            return prop.GetInt64();
        }
        return 0;
    }

    public async Task<DownloadTask> StartDownloadAsync(DownloadTask task, IProgress<DownloadProgressEventArgs>? progress = null, CancellationToken cancellationToken = default)
    {
        var ytDlpPath = _engineService.GetEnginePath(EngineType.YtDlp);
        var ffmpegPath = _engineService.GetEnginePath(EngineType.Ffmpeg);

        if (!File.Exists(ytDlpPath))
            throw new FileNotFoundException("yt-dlp引擎未安装。");

        if (!File.Exists(ffmpegPath))
            throw new FileNotFoundException("ffmpeg引擎未安装。");

        task.Status = DownloadStatus.Downloading;
        task.StartedAt = DateTime.Now;

        System.Diagnostics.Debug.WriteLine($"[YouTubeService] StartDownloadAsync called. Task.SelectedQuality: {task.SelectedQuality}, Task.VideoUrl: {task.VideoUrl}");

        var outputDir = Path.GetDirectoryName(task.OutputPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (!Directory.Exists(outputDir))
            Directory.CreateDirectory(outputDir);

        string qualityArg;
        if (string.IsNullOrEmpty(task.SelectedQuality) || task.SelectedQuality == "best")
        {
            qualityArg = "bestvideo+bestaudio/best";
        }
        else
        {
            var maxHeight = task.SelectedQuality.TrimEnd('p');
            qualityArg = $"bestvideo[height<={maxHeight}]+bestaudio[ext=m4a]";
        }

        var args = $"{BuildCommonArgs()}-f \"{qualityArg}\" --output \"{outputDir}\\%(title)s.%(ext)s\" --merge-output-format mp4 --ffmpeg-location \"{ffmpegPath}\" --no-playlist \"{task.VideoUrl}\"";

        var psi = new ProcessStartInfo
        {
            FileName = ytDlpPath,
            Arguments = args,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = outputDir
        };

        try
        {
            using var process = Process.Start(psi);
            if (process == null)
            {
                task.Status = DownloadStatus.Failed;
                task.ErrorMessage = "无法启动下载进程。";
                return task;
            }

            // 登记运行中的任务，使「取消下载」能真正终止引擎进程
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _runningTasks[task.Id] = new RunningTask(process, cts);

            process.OutputDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    ParseProgress(e.Data, task, progress);
            };

            process.BeginOutputReadLine();

            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                // 取消时必须真正结束进程并等待其退出，否则引擎文件会被一直占用
                task.Status = DownloadStatus.Cancelled;
                TryKill(process);
                return task;
            }

            if (process.ExitCode == 0)
            {
                task.Status = DownloadStatus.Completed;
                task.CompletedAt = DateTime.Now;
                task.Progress = 100;

                if (File.Exists(task.OutputPath))
                {
                    task.TotalBytes = new FileInfo(task.OutputPath).Length;
                }

                DownloadCompleted?.Invoke(this, new DownloadCompletedEventArgs(task, true));
            }
            else
            {
                var error = await process.StandardError.ReadToEndAsync();
                task.Status = DownloadStatus.Failed;
                task.ErrorMessage = $"下载失败 (Exit code: {process.ExitCode}): {error}";
                DownloadCompleted?.Invoke(this, new DownloadCompletedEventArgs(task, false, task.ErrorMessage));
            }
        }
        catch (Exception ex)
        {
            task.Status = DownloadStatus.Failed;
            task.ErrorMessage = ex.Message;
            DownloadCompleted?.Invoke(this, new DownloadCompletedEventArgs(task, false, ex.Message));
        }
        finally
        {
            // 任务结束（含异常/取消）后必须移出注册表，否则字典会持续泄漏
            _runningTasks.TryRemove(task.Id, out _);
        }

        return task;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                // 等待进程真正退出并释放文件句柄
                process.WaitForExit(5000);
            }
        }
        catch
        {
        }
    }

    private void ParseProgress(string data, DownloadTask task, IProgress<DownloadProgressEventArgs>? progress)
    {
        try
        {
            var progressMatch = Regex.Match(data, @"(\d+\.?\d*)%");
            if (progressMatch.Success)
            {
                var percent = double.Parse(progressMatch.Groups[1].Value);
                task.Progress = percent;

                var speedMatch = Regex.Match(data, @"at\s+(.+?)\s+of");
                var etaMatch = Regex.Match(data, @"ETA\s+(.+?)$");

                if (speedMatch.Success)
                    task.DownloadSpeed = speedMatch.Groups[1].Value.Trim();
                if (etaMatch.Success)
                    task.Eta = etaMatch.Groups[1].Value.Trim();

                var eventArgs = new DownloadProgressEventArgs(task.Id, percent, task.DownloadedBytes, task.TotalBytes, task.DownloadSpeed, task.Eta);
                progress?.Report(eventArgs);
                DownloadProgress?.Invoke(this, eventArgs);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// 按任务 ID 取消正在进行的下载：终止对应的引擎进程。
    /// </summary>
    public void CancelDownload(string taskId)
    {
        if (string.IsNullOrEmpty(taskId))
            return;

        if (_runningTasks.TryRemove(taskId, out RunningTask? running))
        {
            running.Cancel();
        }
    }

    /// <summary>
    /// 正在运行的下载任务：持有引擎进程与取消源，供取消操作使用。
    /// </summary>
    private sealed class RunningTask
    {
        private readonly Process _process;
        private readonly CancellationTokenSource _cts;

        public RunningTask(Process process, CancellationTokenSource cts)
        {
            _process = process;
            _cts = cts;
        }

        public void Cancel()
        {
            try
            {
                _cts.Cancel();
            }
            catch
            {
            }

            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(true);
                }
            }
            catch
            {
            }
        }
    }
}

public class DownloadProgressEventArgs : EventArgs
{
    public string TaskId { get; }
    public double Progress { get; }
    public long DownloadedBytes { get; }
    public long TotalBytes { get; }
    public string Speed { get; }
    public string Eta { get; }

    public DownloadProgressEventArgs(string taskId, double progress, long downloaded, long total, string speed, string eta)
    {
        TaskId = taskId;
        Progress = progress;
        DownloadedBytes = downloaded;
        TotalBytes = total;
        Speed = speed;
        Eta = eta;
    }
}

public class DownloadCompletedEventArgs : EventArgs
{
    public DownloadTask Task { get; }
    public bool IsSuccess { get; }
    public string? ErrorMessage { get; }

    public DownloadCompletedEventArgs(DownloadTask task, bool isSuccess, string? errorMessage = null)
    {
        Task = task;
        IsSuccess = isSuccess;
        ErrorMessage = errorMessage;
    }
}