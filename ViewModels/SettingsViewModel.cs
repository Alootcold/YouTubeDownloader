using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public class SettingsViewModel : ViewModelBase
{
    private readonly DownloadEngineService _engineService;
    private readonly SettingsService _settingsService;
    private readonly DialogService _dialogService;
    private readonly DispatcherQueue _dispatcherQueue;

    /// <summary>批量更新时抑制逐个引擎的弹窗，改为结束时统一提示。</summary>
    private bool _suppressUpdateDialog;

    /// <summary>防止 LoadSettings 重入，避免重复启动引擎进程。</summary>
    private int _isLoadingSettings;

    private string _downloadPath = string.Empty;
    private string _convertPath = string.Empty;
    private string _ytDlpVersion = string.Empty;
    private string _ffmpegVersion = string.Empty;
    private string _denoVersion = string.Empty;
    private bool _isYtDlpInstalled;
    private bool _isFfmpegInstalled;
    private bool _isDenoInstalled;
    private bool _isUpdatingYtDlp;
    private bool _isUpdatingFfmpeg;
    private bool _isUpdatingDeno;
    private int _ytDlpProgress;
    private int _ffmpegProgress;
    private int _denoProgress;
    private string _statusMessage = string.Empty;

    public SettingsViewModel()
    {
        _engineService = DownloadEngineService.Instance;
        _settingsService = SettingsService.Instance;
        _dialogService = DialogService.Instance;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        _engineService.EngineUpdateStarted += OnEngineUpdateStarted;
        _engineService.EngineUpdateCompleted += OnEngineUpdateCompleted;
        _engineService.EngineUpdateFailed += OnEngineUpdateFailed;

        BrowseCommand = new RelayCommand(Browse);
        BrowseConvertCommand = new RelayCommand(BrowseConvert);
        UpdateYtDlpCommand = new AsyncRelayCommand(() => UpdateEngineAsync(EngineType.YtDlp));
        UpdateFfmpegCommand = new AsyncRelayCommand(() => UpdateEngineAsync(EngineType.Ffmpeg));
        UpdateDenoCommand = new AsyncRelayCommand(() => UpdateEngineAsync(EngineType.Deno));
        UpdateAllCommand = new AsyncRelayCommand(UpdateAllEnginesAsync);

        LoadSettings();
    }

    public string DownloadPath
    {
        get => _downloadPath;
        set
        {
            if (SetProperty(ref _downloadPath, value))
            {
                _ = _settingsService.SetDownloadPathAsync(value);
            }
        }
    }

    public string ConvertPath
    {
        get => _convertPath;
        set
        {
            if (SetProperty(ref _convertPath, value))
            {
                _ = _settingsService.SetConvertPathAsync(value);
            }
        }
    }

    public string YtDlpVersion
    {
        get => _ytDlpVersion;
        set => SetProperty(ref _ytDlpVersion, value);
    }

    public string FfmpegVersion
    {
        get => _ffmpegVersion;
        set => SetProperty(ref _ffmpegVersion, value);
    }

    public string DenoVersion
    {
        get => _denoVersion;
        set => SetProperty(ref _denoVersion, value);
    }

    public bool IsYtDlpInstalled
    {
        get => _isYtDlpInstalled;
        set => SetProperty(ref _isYtDlpInstalled, value);
    }

    public bool IsFfmpegInstalled
    {
        get => _isFfmpegInstalled;
        set => SetProperty(ref _isFfmpegInstalled, value);
    }

    public bool IsDenoInstalled
    {
        get => _isDenoInstalled;
        set => SetProperty(ref _isDenoInstalled, value);
    }

    public bool IsUpdatingYtDlp
    {
        get => _isUpdatingYtDlp;
        set => SetProperty(ref _isUpdatingYtDlp, value);
    }

    public bool IsUpdatingFfmpeg
    {
        get => _isUpdatingFfmpeg;
        set => SetProperty(ref _isUpdatingFfmpeg, value);
    }

    public bool IsUpdatingDeno
    {
        get => _isUpdatingDeno;
        set => SetProperty(ref _isUpdatingDeno, value);
    }

    public int YtDlpProgress
    {
        get => _ytDlpProgress;
        set => SetProperty(ref _ytDlpProgress, value);
    }

    public int FfmpegProgress
    {
        get => _ffmpegProgress;
        set => SetProperty(ref _ffmpegProgress, value);
    }

    public int DenoProgress
    {
        get => _denoProgress;
        set => SetProperty(ref _denoProgress, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public RelayCommand BrowseCommand { get; }
    public RelayCommand BrowseConvertCommand { get; }
    public AsyncRelayCommand UpdateYtDlpCommand { get; }
    public AsyncRelayCommand UpdateFfmpegCommand { get; }
    public AsyncRelayCommand UpdateDenoCommand { get; }
    public AsyncRelayCommand UpdateAllCommand { get; }

    /// <summary>
    /// 重新读取设置与引擎版本。
    /// 用互斥标记避免批量更新时重复触发多次版本探测（每次探测都会启动引擎进程）。
    /// </summary>
    private async void LoadSettings()
    {
        if (Interlocked.Exchange(ref _isLoadingSettings, 1) == 1)
            return;

        try
        {
            var settings = _settingsService.GetSettings();
            _dispatcherQueue.TryEnqueue(() =>
            {
                DownloadPath = settings.DownloadPath;
                ConvertPath = _settingsService.GetConvertPath();
            });

            _dispatcherQueue.TryEnqueue(() =>
            {
                IsYtDlpInstalled = _engineService.IsEngineInstalled(EngineType.YtDlp);
                IsFfmpegInstalled = _engineService.IsEngineInstalled(EngineType.Ffmpeg);
                IsDenoInstalled = _engineService.IsEngineInstalled(EngineType.Deno);
            });

            var ytDlpVer = await _engineService.GetEngineVersionAsync(EngineType.YtDlp);
            _dispatcherQueue.TryEnqueue(() =>
            {
                YtDlpVersion = IsYtDlpInstalled ? (ytDlpVer ?? "未知版本") : "未安装";
            });

            var ffmpegVer = await _engineService.GetEngineVersionAsync(EngineType.Ffmpeg);
            _dispatcherQueue.TryEnqueue(() =>
            {
                FfmpegVersion = IsFfmpegInstalled ? (ffmpegVer ?? "未知版本") : "未安装";
            });

            var denoVer = await _engineService.GetEngineVersionAsync(EngineType.Deno);
            _dispatcherQueue.TryEnqueue(() =>
            {
                DenoVersion = IsDenoInstalled ? (denoVer ?? "未知版本") : "未安装";
            });
        }
        catch (Exception ex)
        {
            // async void 的异常会直接终止进程，这里必须兜住
            System.Diagnostics.Debug.WriteLine($"[SettingsViewModel] LoadSettings 错误: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _isLoadingSettings, 0);
        }
    }

    private async void Browse()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary;
            picker.FileTypeFilter.Add("*");

            var mainWindow = MainWindow.Instance;
            if (mainWindow != null)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }

            var folder = await picker.PickSingleFolderAsync();
            if (folder != null)
            {
                DownloadPath = folder.Path;
            }
        }
        catch (Exception ex)
        {
            // 用户取消选择会抛异常，async void 下必须捕获，否则进程直接终止
            System.Diagnostics.Debug.WriteLine($"[SettingsViewModel] Browse 错误: {ex.Message}");
        }
    }

    private async void BrowseConvert()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.VideosLibrary;
            picker.FileTypeFilter.Add("*");

            var mainWindow = MainWindow.Instance;
            if (mainWindow != null)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }

            var folder = await picker.PickSingleFolderAsync();
            if (folder != null)
            {
                ConvertPath = folder.Path;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SettingsViewModel] BrowseConvert 错误: {ex.Message}");
        }
    }

    private async Task UpdateEngineAsync(EngineType type)
    {
        // 更新按钮的禁用状态依赖该标记，必须在开始前就置位，否则失败时按钮始终可用
        _dispatcherQueue.TryEnqueue(() =>
        {
            switch (type)
            {
                case EngineType.YtDlp:
                    IsUpdatingYtDlp = true;
                    break;
                case EngineType.Ffmpeg:
                    IsUpdatingFfmpeg = true;
                    break;
                case EngineType.Deno:
                    IsUpdatingDeno = true;
                    break;
            }
        });

        var progress = new Progress<int>(p =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                switch (type)
                {
                    case EngineType.YtDlp:
                        YtDlpProgress = p;
                        break;
                    case EngineType.Ffmpeg:
                        FfmpegProgress = p;
                        break;
                    case EngineType.Deno:
                        DenoProgress = p;
                        break;
                }
            });
        });

        var success = await _engineService.UpdateEngineAsync(type, progress);

        _dispatcherQueue.TryEnqueue(() =>
        {
            switch (type)
            {
                case EngineType.YtDlp:
                    IsUpdatingYtDlp = false;
                    YtDlpProgress = 0;
                    break;
                case EngineType.Ffmpeg:
                    IsUpdatingFfmpeg = false;
                    FfmpegProgress = 0;
                    break;
                case EngineType.Deno:
                    IsUpdatingDeno = false;
                    DenoProgress = 0;
                    break;
            }

            if (!success && string.IsNullOrEmpty(StatusMessage))
            {
                StatusMessage = "更新失败，请查看上方错误信息。";
            }
        });
    }

    private async Task UpdateAllEnginesAsync()
    {
        // 批量更新时三个引擎会依次完成，逐个弹窗会导致并发打开 ContentDialog，
        // 这里抑制单引擎弹窗，结束后统一提示一次
        _suppressUpdateDialog = true;
        try
        {
            await UpdateEngineAsync(EngineType.YtDlp);
            await UpdateEngineAsync(EngineType.Ffmpeg);
            await UpdateEngineAsync(EngineType.Deno);
        }
        finally
        {
            _suppressUpdateDialog = false;
        }

        LoadSettings();

        await _dialogService.ShowInfoAsync(
            "更新完成",
            "yt-dlp 已更新完成，请重启应用程序以使用新版本。ffmpeg 与 Deno 为内置引擎，无需更新。",
            "确定",
            _dispatcherQueue);
    }

    private void OnEngineUpdateStarted(object? sender, EngineUpdateEventArgs e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            StatusMessage = $"正在更新{e.EngineName}...";
        });
    }

    private void OnEngineUpdateCompleted(object? sender, EngineUpdateEventArgs e)
    {
        // 必须在事件触发的同步时刻判断是否弹窗。
        // 若把判断放进 TryEnqueue 回调里，批量更新时 finally 里的
        // _suppressUpdateDialog = false 可能已经执行完，导致事件弹窗
        // 与批量结束后的统一提示重复弹两次。
        bool suppress = _suppressUpdateDialog;

        _dispatcherQueue.TryEnqueue(() =>
        {
            StatusMessage = $"{e.EngineName} 已更新到版本: {e.Version}";
            LoadSettings();
        });

        if (!suppress)
        {
            // 事件回调里不能 await，这里把弹窗交给 DialogService 自行串行处理
            _ = ShowUpdateNotificationAsync(e.EngineName);
        }
    }

    private void OnEngineUpdateFailed(object? sender, EngineUpdateEventArgs e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            StatusMessage = $"{e.EngineName} 更新失败: {e.ErrorMessage}";
        });
    }

    private async Task ShowUpdateNotificationAsync(string engineName)
    {
        await _dialogService.ShowInfoAsync(
            "更新完成",
            $"{engineName} 已成功更新！请重启应用程序以使用新版本。",
            "确定",
            _dispatcherQueue);
    }
}