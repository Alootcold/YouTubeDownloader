using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public class SettingsViewModel : ViewModelBase, IDisposable
{
    private readonly DownloadEngineService _engineService;
    private readonly SettingsService _settingsService;
    private readonly DialogService _dialogService;
    private readonly DispatcherQueue _dispatcherQueue;
    private readonly EngineUpdateService _updateService;
    private readonly CookieService _cookieService;

    /// <summary>批量更新时抑制逐个引擎的弹窗，改为结束时统一提示。</summary>
    private bool _suppressUpdateDialog;

    /// <summary>串行化引擎状态刷新，避免并发启动引擎进程。</summary>
    private readonly SemaphoreSlim _loadGate = new(1, 1);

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
    private bool _isCheckingUpdate;
    private bool _hasCheckedUpdate;
    private bool _isUpdateAvailable;
    private string _latestVersion = string.Empty;
    private bool _hasCookies;

    public SettingsViewModel()
    {
        _engineService = DownloadEngineService.Instance;
        _settingsService = SettingsService.Instance;
        _dialogService = DialogService.Instance;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _cookieService = CookieService.Instance;

        _engineService.EngineUpdateStarted += OnEngineUpdateStarted;
        _engineService.EngineUpdateCompleted += OnEngineUpdateCompleted;
        _engineService.EngineUpdateFailed += OnEngineUpdateFailed;

        BrowseCommand = new RelayCommand(Browse);
        BrowseConvertCommand = new RelayCommand(BrowseConvert);
        UpdateYtDlpCommand = new AsyncRelayCommand(() => UpdateEngineAsync(EngineType.YtDlp));
        UpdateFfmpegCommand = new AsyncRelayCommand(() => UpdateEngineAsync(EngineType.Ffmpeg));
        UpdateDenoCommand = new AsyncRelayCommand(() => UpdateEngineAsync(EngineType.Deno));
        UpdateAllCommand = new AsyncRelayCommand(UpdateAllEnginesAsync);
        CheckUpdateCommand = new AsyncRelayCommand(CheckUpdateAsync);
        ImportCookiesCommand = new AsyncRelayCommand(ImportCookiesAsync);
        ClearCookiesCommand = new AsyncRelayCommand(ClearCookiesAsync);

        _updateService = EngineUpdateService.Instance;
        _updateService.UpdateAvailableChanged += OnUpdateAvailableChanged;

        // 检查可能早于本页面创建完成（应用启动时就会检查），
        // 事件不会补发，这里把服务已有的状态同步过来。
        SyncUpdateState();

        RefreshCookieState();

        _ = LoadSettingsAsync();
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
        set
        {
            if (SetProperty(ref _ytDlpVersion, value))
            {
                OnPropertyChanged(nameof(UpdateStatusText));
            }
        }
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

    /// <summary>是否正在检查更新。</summary>
    public bool IsCheckingUpdate
    {
        get => _isCheckingUpdate;
        set
        {
            if (SetProperty(ref _isCheckingUpdate, value))
            {
                OnPropertyChanged(nameof(UpdateStatusText));
            }
        }
    }

    /// <summary>是否已执行过一次检查（用于决定"更新"按钮是否置灰）。</summary>
    public bool HasCheckedUpdate
    {
        get => _hasCheckedUpdate;
        set
        {
            if (SetProperty(ref _hasCheckedUpdate, value))
            {
                OnPropertyChanged(nameof(CanUpdateYtDlp));
                OnPropertyChanged(nameof(UpdateStatusText));
            }
        }
    }

    /// <summary>是否存在可用更新。</summary>
    public bool IsUpdateAvailable
    {
        get => _isUpdateAvailable;
        set
        {
            if (SetProperty(ref _isUpdateAvailable, value))
            {
                OnPropertyChanged(nameof(CanUpdateYtDlp));
                OnPropertyChanged(nameof(UpdateStatusText));
            }
        }
    }

    /// <summary>检测到的最新版本号。</summary>
    public string LatestVersion
    {
        get => _latestVersion;
        set
        {
            if (SetProperty(ref _latestVersion, value))
            {
                OnPropertyChanged(nameof(UpdateStatusText));
            }
        }
    }

    /// <summary>
    /// "更新"按钮是否可点击：
    /// 尚未检查 → 可点；已是最新版本 → 置灰；检测到新版本 → 可点。
    /// </summary>
    public bool CanUpdateYtDlp => !IsUpdatingYtDlp && (!HasCheckedUpdate || IsUpdateAvailable);

    /// <summary>检查结果提示文案，显示在引擎区。</summary>
    public string UpdateStatusText
    {
        get
        {
            if (IsCheckingUpdate)
                return "正在检查 yt-dlp 更新…";

            if (!HasCheckedUpdate)
                return string.Empty;

            if (IsUpdateAvailable)
                return $"发现新版本 {LatestVersion}，点击“更新”获取";

            return $"当前已是最新版本 ({YtDlpVersion})";
        }
    }

    public bool IsUpdatingYtDlp
    {
        get => _isUpdatingYtDlp;
        set
        {
            if (SetProperty(ref _isUpdatingYtDlp, value))
            {
                OnPropertyChanged(nameof(CanUpdateYtDlp));
                OnPropertyChanged(nameof(UpdateStatusText));
            }
        }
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

    /// <summary>是否已导入登录 Cookies。</summary>
    public bool HasCookies
    {
        get => _hasCookies;
        private set
        {
            if (SetProperty(ref _hasCookies, value))
            {
                OnPropertyChanged(nameof(CookieStatusText));
            }
        }
    }

    /// <summary>登录 Cookies 的状态说明。</summary>
    public string CookieStatusText
    {
        get
        {
            if (!HasCookies)
                return "未导入 Cookies";

            var importedAt = _cookieService.CookieImportedAt;
            string time = importedAt.HasValue ? importedAt.Value.ToString("yyyy-MM-dd HH:mm") : string.Empty;

            return string.IsNullOrEmpty(time)
                ? $"已导入 {_cookieService.CookieCount} 个 Cookie"
                : $"已导入 {_cookieService.CookieCount} 个 Cookie · {time}";
        }
    }

    public RelayCommand BrowseCommand { get; }
    public RelayCommand BrowseConvertCommand { get; }
    public AsyncRelayCommand UpdateYtDlpCommand { get; }
    public AsyncRelayCommand UpdateFfmpegCommand { get; }
    public AsyncRelayCommand UpdateDenoCommand { get; }
    public AsyncRelayCommand UpdateAllCommand { get; }
    public AsyncRelayCommand CheckUpdateCommand { get; }
    public AsyncRelayCommand ImportCookiesCommand { get; }
    public AsyncRelayCommand ClearCookiesCommand { get; }

    /// <summary>
    /// 重新读取设置与引擎版本。
    /// 用信号量串行化所有调用：既避免重复启动引擎进程，又保证每次调用都会真正执行。
    /// 之前用互斥标记直接丢弃并发调用，会导致更新完成后的刷新被跳过，界面版本状态不更新。
    /// </summary>
    private async Task LoadSettingsAsync()
    {
        await _loadGate.WaitAsync();
        try
        {
            var settings = _settingsService.GetSettings();

            // 先取快照再 await：等待期间引擎文件可能被更新/删除，
            // 直接在 UI 回调里读属性会出现"未安装却显示版本"之类的错乱。
            bool ytDlpInstalled = _engineService.IsEngineInstalled(EngineType.YtDlp);
            bool ffmpegInstalled = _engineService.IsEngineInstalled(EngineType.Ffmpeg);
            bool denoInstalled = _engineService.IsEngineInstalled(EngineType.Deno);

            _dispatcherQueue.TryEnqueue(() =>
            {
                DownloadPath = settings.DownloadPath;
                ConvertPath = _settingsService.GetConvertPath();

                IsYtDlpInstalled = ytDlpInstalled;
                IsFfmpegInstalled = ffmpegInstalled;
                IsDenoInstalled = denoInstalled;
            });

            var ytDlpVer = await _engineService.GetEngineVersionAsync(EngineType.YtDlp);
            var ffmpegVer = await _engineService.GetEngineVersionAsync(EngineType.Ffmpeg);
            var denoVer = await _engineService.GetEngineVersionAsync(EngineType.Deno);

            _dispatcherQueue.TryEnqueue(() =>
            {
                YtDlpVersion = ytDlpInstalled ? (ytDlpVer ?? "未知版本") : "未安装";
                FfmpegVersion = ffmpegInstalled ? (ffmpegVer ?? "未知版本") : "未安装";
                DenoVersion = denoInstalled ? (denoVer ?? "未知版本") : "未安装";

                OnPropertyChanged(nameof(CanUpdateYtDlp));
                OnPropertyChanged(nameof(UpdateStatusText));
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SettingsViewModel] LoadSettings 错误: {ex.Message}");
        }
        finally
        {
            _loadGate.Release();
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

    /// <summary>
    /// 导入登录 Cookies 文件。
    /// yt-dlp 只认 Netscape 格式的 cookies.txt，格式不符时由 CookieService 直接判失败。
    /// </summary>
    private async Task ImportCookiesAsync()
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads;
            picker.FileTypeFilter.Add(".txt");

            var mainWindow = MainWindow.Instance;
            if (mainWindow != null)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(mainWindow);
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
            }

            var file = await picker.PickSingleFileAsync();
            if (file == null)
                return;

            var result = await _cookieService.ImportAsync(file);
            if (!result.Success)
            {
                await _dialogService.ShowInfoAsync(
                    "导入失败",
                    result.ErrorMessage ?? "未知错误。",
                    "确定",
                    _dispatcherQueue);
                return;
            }

            RefreshCookieState();

            await _dialogService.ShowInfoAsync(
                "导入成功",
                $"已导入 {result.Count} 个 Cookie，解析与下载时会自动带上登录状态。",
                "确定",
                _dispatcherQueue);
        }
        catch (Exception ex)
        {
            // 用户取消选择会抛异常，必须捕获，否则异常会逃逸成未处理任务异常
            System.Diagnostics.Debug.WriteLine($"[SettingsViewModel] ImportCookies 错误: {ex.Message}");
        }
    }

    /// <summary>清除已导入的登录 Cookies。</summary>
    private async Task ClearCookiesAsync()
    {
        try
        {
            _cookieService.Clear();
            RefreshCookieState();

            await _dialogService.ShowInfoAsync(
                "已清除",
                "登录 Cookies 已删除，解析与下载将不再携带登录状态。",
                "确定",
                _dispatcherQueue);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SettingsViewModel] ClearCookies 错误: {ex.Message}");
        }
    }

    /// <summary>刷新登录 Cookies 的状态显示。</summary>
    private void RefreshCookieState()
    {
        HasCookies = _cookieService.HasCookies;

        // 重复导入时 HasCookies 没有变化，状态文字（条数与时间）仍需刷新
        OnPropertyChanged(nameof(CookieStatusText));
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

        _ = LoadSettingsAsync();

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
            StatusMessage = string.IsNullOrWhiteSpace(e.Version)
                ? $"{e.EngineName} 已更新完成"
                : $"{e.EngineName} 已更新到版本: {e.Version}";
            _ = LoadSettingsAsync();
        });

        // 更新完成后重读本地版本，"已是最新"状态与首页提示同步刷新
        _ = _updateService.RefreshLocalStateAsync();

        if (!suppress)
        {
            // 事件回调里不能 await，这里把弹窗交给 DialogService 自行串行处理
            _ = ShowUpdateNotificationAsync(e.EngineName);
        }
    }

    /// <summary>页面离开时解除服务事件订阅，避免旧实例继续响应造成重复弹窗/泄漏。</summary>
    public void Dispose()
    {
        _engineService.EngineUpdateStarted -= OnEngineUpdateStarted;
        _engineService.EngineUpdateCompleted -= OnEngineUpdateCompleted;
        _engineService.EngineUpdateFailed -= OnEngineUpdateFailed;
        _updateService.UpdateAvailableChanged -= OnUpdateAvailableChanged;
    }

    /// <summary>手动检查 yt-dlp 是否有新版本，结果以弹窗提示。</summary>
    private async Task CheckUpdateAsync()
    {
        if (IsCheckingUpdate)
            return;

        IsCheckingUpdate = true;
        OnPropertyChanged(nameof(UpdateStatusText));

        try
        {
            // 手动点击"检查更新"必须真正发起请求，不受节流限制
            _updateService.ForceNextCheck();
            var result = await _updateService.CheckYtDlpAsync();

            if (!result.Success)
            {
                await _dialogService.ShowInfoAsync(
                    "检查更新失败",
                    result.ErrorMessage ?? "无法获取 yt-dlp 最新版本信息，请检查网络连接。",
                    "确定",
                    _dispatcherQueue);
                return;
            }

            if (result.HasUpdate)
            {
                await _dialogService.ShowInfoAsync(
                    "发现新版本",
                    $"检测到 yt-dlp 最新版本 {result.LatestVersion}" +
                    (string.IsNullOrWhiteSpace(result.CurrentVersion)
                        ? "，当前尚未安装 yt-dlp。"
                        : $"，当前版本为 {result.CurrentVersion}。") +
                    "\n请在下方点击“更新”完成升级。",
                    "确定",
                    _dispatcherQueue);
            }
            else
            {
                await _dialogService.ShowInfoAsync(
                    "无需更新",
                    $"当前 yt-dlp 已是最新版本 ({result.CurrentVersion ?? result.LatestVersion})。",
                    "确定",
                    _dispatcherQueue);
            }
        }
        finally
        {
            IsCheckingUpdate = false;
            OnPropertyChanged(nameof(UpdateStatusText));
        }
    }

    /// <summary>把引擎更新服务当前已有的状态同步到本地属性。</summary>
    private void SyncUpdateState()
    {
        var last = _updateService.LastResult;
        HasCheckedUpdate = last is { Success: true };
        IsUpdateAvailable = _updateService.HasUpdate;
        LatestVersion = _updateService.LatestVersion ?? string.Empty;

        OnPropertyChanged(nameof(CanUpdateYtDlp));
        OnPropertyChanged(nameof(UpdateStatusText));
    }

    /// <summary>版本检查状态变化时刷新按钮可用性与提示文案。</summary>
    private void OnUpdateAvailableChanged(object? sender, EngineUpdateCheckResult result)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            HasCheckedUpdate = result.Success;
            IsUpdateAvailable = result.HasUpdate;
            LatestVersion = result.LatestVersion ?? string.Empty;

            OnPropertyChanged(nameof(CanUpdateYtDlp));
            OnPropertyChanged(nameof(UpdateStatusText));
        });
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