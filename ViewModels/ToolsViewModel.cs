using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public class ToolsViewModel : ViewModelBase
{
    private readonly ToolService _toolService;
    private readonly SettingsService _settingsService;
    private readonly DialogService _dialogService;
    private readonly DispatcherQueue _dispatcherQueue;

    // 媒体信息
    private string _probeFilePath = string.Empty;
    private MediaInfo? _mediaInfo;
    private bool _isProbing;

    // 格式转换
    private string _convertFilePath = string.Empty;
    private string _convertTargetFormat = "mp4";
    private bool _isConverting;
    private double _convertProgress;
    private string _convertLog = string.Empty;

    // 脚本运行
    private string _scriptCode = string.Empty;
    private bool _isRunningScript;
    private string _scriptOutput = string.Empty;

    private string _statusMessage = string.Empty;
    private CancellationTokenSource? _cts;

    public ToolsViewModel()
    {
        _toolService = ToolService.Instance;
        _settingsService = SettingsService.Instance;
        _dialogService = DialogService.Instance;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        PickProbeFileCommand = new AsyncRelayCommand(PickProbeFileAsync);
        PickConvertFileCommand = new AsyncRelayCommand(PickConvertFileAsync);
        RunConvertCommand = new AsyncRelayCommand(RunConvertAsync, () => !IsConverting);
        RunScriptCommand = new AsyncRelayCommand(RunScriptAsync, () => !IsRunningScript);
        CancelCommand = new RelayCommand(Cancel, () => IsConverting || IsRunningScript);
        OpenOutputFolderCommand = new RelayCommand(OpenOutputFolder);
        ClearLogCommand = new RelayCommand(() => ConvertLog = string.Empty);
    }

    // ---------- 媒体信息 ----------

    public string ProbeFilePath
    {
        get => _probeFilePath;
        set => SetProperty(ref _probeFilePath, value);
    }

    public MediaInfo? MediaInfo
    {
        get => _mediaInfo;
        set
        {
            if (SetProperty(ref _mediaInfo, value))
            {
                OnPropertyChanged(nameof(HasMediaInfo));
            }
        }
    }

    public bool HasMediaInfo => _mediaInfo != null;

    public bool IsProbing
    {
        get => _isProbing;
        set => SetProperty(ref _isProbing, value);
    }

    // ---------- 格式转换 ----------

    public string ConvertFilePath
    {
        get => _convertFilePath;
        set => SetProperty(ref _convertFilePath, value);
    }

    public string ConvertTargetFormat
    {
        get => _convertTargetFormat;
        set => SetProperty(ref _convertTargetFormat, value);
    }

    public bool IsConverting
    {
        get => _isConverting;
        set
        {
            if (SetProperty(ref _isConverting, value))
            {
                OnPropertyChanged(nameof(CanConvert));
                RefreshCommandStates();
            }
        }
    }

    public double ConvertProgress
    {
        get => _convertProgress;
        set => SetProperty(ref _convertProgress, value);
    }

    public string ConvertLog
    {
        get => _convertLog;
        set => SetProperty(ref _convertLog, value);
    }

    // ---------- 脚本运行 ----------

    public string ScriptCode
    {
        get => _scriptCode;
        set => SetProperty(ref _scriptCode, value);
    }

    public bool IsRunningScript
    {
        get => _isRunningScript;
        set
        {
            if (SetProperty(ref _isRunningScript, value))
            {
                OnPropertyChanged(nameof(CanRunScript));
                RefreshCommandStates();
            }
        }
    }

    public string ScriptOutput
    {
        get => _scriptOutput;
        set => SetProperty(ref _scriptOutput, value);
    }

    // ---------- 通用 ----------

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public bool CanConvert => !IsConverting && !string.IsNullOrWhiteSpace(ConvertFilePath);
    public bool CanRunScript => !IsRunningScript && !string.IsNullOrWhiteSpace(ScriptCode);

    public ObservableCollection<string> TargetFormats { get; } = new()
    {
        "mp4", "mkv", "webm", "mov", "avi", "mp3", "m4a", "wav", "flac"
    };

    public AsyncRelayCommand PickProbeFileCommand { get; }
    public AsyncRelayCommand PickConvertFileCommand { get; }
    public AsyncRelayCommand RunConvertCommand { get; }
    public AsyncRelayCommand RunScriptCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand OpenOutputFolderCommand { get; }
    public RelayCommand ClearLogCommand { get; }

    /// <summary>
    /// 「取消」的可用状态取自 Command.CanExecute，而 WinUI 只在 CanExecuteChanged 触发时
    /// 才会重新求值。CancelCommand 是 RelayCommand，永远不会被自己执行，也就永远不会
    /// 自动刷新，所以必须在转换/脚本状态变化时主动通知，否则它会一直停在初始的禁用态。
    /// </summary>
    private void RefreshCommandStates()
    {
        CancelCommand.RaiseCanExecuteChanged();
    }

    private async Task PickProbeFileAsync()
    {
        var file = await PickMediaFileAsync();
        if (file == null) return;

        ProbeFilePath = file;
        await ProbeAsync();
    }

    private async Task ProbeAsync()
    {
        if (string.IsNullOrWhiteSpace(ProbeFilePath))
            return;

        if (!_toolService.IsFfprobeAvailable)
        {
            StatusMessage = "ffprobe 未安装，请在设置中更新 ffmpeg 引擎。";
            return;
        }

        IsProbing = true;
        StatusMessage = "正在读取媒体信息...";

        try
        {
            var info = await _toolService.ProbeAsync(ProbeFilePath);
            MediaInfo = info;

            StatusMessage = info != null
                ? "媒体信息读取完成。"
                : "读取失败，请确认文件有效。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"读取失败: {ex.Message}";
        }
        finally
        {
            IsProbing = false;
        }
    }

    private async Task PickConvertFileAsync()
    {
        var file = await PickMediaFileAsync();
        if (file == null) return;

        ConvertFilePath = file;
        OnPropertyChanged(nameof(CanConvert));
    }

    private async Task RunConvertAsync()
    {
        if (string.IsNullOrWhiteSpace(ConvertFilePath))
            return;

        if (!_toolService.IsFfmpegAvailable)
        {
            StatusMessage = "ffmpeg 引擎不可用，请确认应用安装完整。";
            return;
        }

        var sourcePath = ConvertFilePath;
        var format = ConvertTargetFormat;
        var outputPath = BuildOutputPath(sourcePath, format);

        // 确保输出目录存在
        try
        {
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }
        catch
        {
        }

        IsConverting = true;
        ConvertProgress = 0;
        ConvertLog = string.Empty;
        StatusMessage = "正在转换...";
        _cts = new CancellationTokenSource();

        var logProgress = new Progress<string>(line =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                ConvertLog = string.IsNullOrEmpty(ConvertLog) ? line : ConvertLog + Environment.NewLine + line;
            });
        });

        // ToolService 已从 ffmpeg 的 Duration 行算出百分比，这里直接接收
        var barProgress = new Progress<double>(percent =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                ConvertProgress = percent;
            });
        });

        try
        {
            var args = BuildConvertArguments(sourcePath, outputPath, format);
            var result = await _toolService.RunFfmpegAsync(args, logProgress, barProgress, _cts.Token);

            if (result.IsCancelled)
            {
                StatusMessage = "转换已取消。";
            }
            else if (result.IsSuccess)
            {
                ConvertProgress = 100;
                StatusMessage = $"转换完成: {Path.GetFileName(outputPath)}";
                App.LogCrash("[转换完成] " + outputPath);
                _ = _dialogService.ShowInfoAsync(
                    "转换完成",
                    $"文件已保存到：\n{outputPath}",
                    "确定",
                    _dispatcherQueue);
            }
            else
            {
                var reason = FirstErrorLine(result);
                StatusMessage = $"转换失败: {reason}";
                _ = _dialogService.ShowInfoAsync(
                    "转换失败",
                    reason,
                    "确定",
                    _dispatcherQueue);
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "转换已取消。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"转换失败: {ex.Message}";
            _ = _dialogService.ShowInfoAsync(
                "转换失败",
                ex.Message,
                "确定",
                _dispatcherQueue);
        }
        finally
        {
            IsConverting = false;
            _cts?.Dispose();
            _cts = null;
            OnPropertyChanged(nameof(CanConvert));
        }
    }

    private async Task RunScriptAsync()
    {
        if (string.IsNullOrWhiteSpace(ScriptCode))
            return;

        if (!_toolService.IsDenoAvailable)
        {
            StatusMessage = "Deno 引擎不可用，请确认应用安装完整。";
            return;
        }

        IsRunningScript = true;
        ScriptOutput = string.Empty;
        StatusMessage = "脚本执行中...";
        _cts = new CancellationTokenSource();

        var logProgress = new Progress<string>(line =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                ScriptOutput = string.IsNullOrEmpty(ScriptOutput) ? line : ScriptOutput + Environment.NewLine + line;
            });
        });

        try
        {
            var scriptPath = Path.Combine(
                Path.GetTempPath(),
                $"ytd_tool_{Guid.NewGuid():N}.ts");

            await File.WriteAllTextAsync(scriptPath, ScriptCode);

            try
            {
                var args = $"run --allow-all --no-check \"{scriptPath}\"";
                var result = await _toolService.RunDenoAsync(args, logProgress, _cts.Token);

                if (result.IsCancelled)
                {
                    StatusMessage = "脚本已取消。";
                }
                else if (result.IsSuccess)
                {
                    StatusMessage = "脚本执行完成。";
                }
                else
                {
                    StatusMessage = $"脚本执行失败: {FirstErrorLine(result)}";
                }
            }
            finally
            {
                try { File.Delete(scriptPath); } catch { }
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "脚本已取消。";
        }
        catch (Exception ex)
        {
            StatusMessage = $"脚本执行失败: {ex.Message}";
        }
        finally
        {
            IsRunningScript = false;
            _cts?.Dispose();
            _cts = null;
            OnPropertyChanged(nameof(CanRunScript));
        }
    }

    private void Cancel()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
        }
    }

    private void OpenOutputFolder()
    {
        // 打开格式转换的输出目录（可在偏好中设置），而非 YouTube 下载目录
        var folder = _settingsService.GetConvertPath();

        if (!Directory.Exists(folder))
        {
            try { Directory.CreateDirectory(folder); }
            catch { }
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch
        {
            StatusMessage = $"无法打开目录: {folder}";
        }
    }

    private async Task<string?> PickMediaFileAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary;
        picker.FileTypeFilter.Add("*");

        var mainWindow = MainWindow.Instance;
        if (mainWindow != null)
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        }

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    private string BuildOutputPath(string sourcePath, string format)
    {
        var dir = _settingsService.GetConvertPath();
        var name = Path.GetFileNameWithoutExtension(sourcePath);
        return Path.Combine(dir, $"{name}_converted.{format}");
    }

    private static string BuildConvertArguments(string sourcePath, string outputPath, string format)
    {
        return format switch
        {
            "mp3" => $"-i \"{sourcePath}\" -vn -c:a libmp3lame -q:a 2 \"{outputPath}\"",
            "m4a" => $"-i \"{sourcePath}\" -vn -c:a aac -b:a 192k \"{outputPath}\"",
            "wav" => $"-i \"{sourcePath}\" -vn -c:a pcm_s16le \"{outputPath}\"",
            "flac" => $"-i \"{sourcePath}\" -vn -c:a flac \"{outputPath}\"",
            "webm" => $"-i \"{sourcePath}\" -c:v libvpx-vp9 -crf 32 -b:v 0 -c:a libopus \"{outputPath}\"",
            "mkv" => $"-i \"{sourcePath}\" -c:v libx264 -preset medium -crf 23 -c:a aac \"{outputPath}\"",
            "mov" => $"-i \"{sourcePath}\" -c:v libx264 -preset medium -crf 23 -c:a aac \"{outputPath}\"",
            "avi" => $"-i \"{sourcePath}\" -c:v mpeg4 -q:v 4 -c:a libmp3lame \"{outputPath}\"",
            _ => $"-i \"{sourcePath}\" -c:v libx264 -preset medium -crf 23 -c:a aac -movflags +faststart \"{outputPath}\""
        };
    }

    private static string FirstErrorLine(ProcessResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            var lines = result.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var last = lines.LastOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(last))
                return last;
        }

        if (!string.IsNullOrWhiteSpace(result.Output))
        {
            var lines = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var last = lines.LastOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(last))
                return last;
        }

        return $"退出码 {result.ExitCode}";
    }
}
