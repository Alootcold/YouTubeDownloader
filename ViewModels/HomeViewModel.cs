using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public class HomeViewModel : ViewModelBase, IDisposable
{
    private readonly YouTubeService _youTubeService;
    private readonly DownloadEngineService _engineService;
    private readonly SettingsService _settingsService;
    private readonly HistoryService _historyService;
    private readonly EngineUpdateService _updateService;
    private readonly DispatcherQueue _dispatcherQueue;

    private string _videoUrl = string.Empty;
    private VideoInfo? _videoInfo;
    private DownloadTask? _currentTask;
    private bool _isLoading;
    private bool _isDownloading;
    private double _downloadProgress;
    private string _downloadStatus = "等待中";
    private string _downloadSpeed = string.Empty;
    private string _errorMessage = string.Empty;
    private string _selectedQuality = "best";
    private string _updateNotice = string.Empty;
    private bool _hasUpdateNotice;
    private bool _isCheckingUpdate;
    private EngineUpdateNoticeKind _updateNoticeKind;
    private string _downloadProgressText = "0%";
    private CancellationTokenSource? _cancellationTokenSource;

    public HomeViewModel()
    {
        _youTubeService = YouTubeService.Instance;
        _engineService = DownloadEngineService.Instance;
        _settingsService = SettingsService.Instance;
        _historyService = HistoryService.Instance;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        _youTubeService.DownloadProgress += OnDownloadProgress;
        _youTubeService.DownloadCompleted += OnDownloadCompleted;

        _updateService = EngineUpdateService.Instance;
        _updateService.UpdateAvailableChanged += OnUpdateAvailableChanged;
        _updateService.CheckingChanged += OnCheckingChanged;

        // 检查可能早于本页面创建完成，事件不会补发，这里同步已有结果。
        var last = _updateService.LastResult;
        if (last is not null)
        {
            OnUpdateAvailableChanged(this, last);
        }

        GoToSettingsCommand = new RelayCommand(GoToSettings);

        ParseCommand = new AsyncRelayCommand(ParseVideoAsync);
        DownloadCommand = new AsyncRelayCommand(StartDownloadAsync, () => VideoInfo != null && !IsDownloading);
        CancelCommand = new RelayCommand(CancelDownload, () => IsDownloading);
        ClearCommand = new RelayCommand(Clear);
    }

    public string VideoUrl
    {
        get => _videoUrl;
        set
        {
            if (SetProperty(ref _videoUrl, value))
            {
                OnPropertyChanged(nameof(CanParse));
            }
        }
    }

    public VideoInfo? VideoInfo
    {
        get => _videoInfo;
        set
        {
            if (SetProperty(ref _videoInfo, value))
            {
                OnPropertyChanged(nameof(HasVideoInfo));
                OnPropertyChanged(nameof(CanDownload));
                RefreshCommandStates();
            }
        }
    }

    public DownloadTask? CurrentTask
    {
        get => _currentTask;
        set => SetProperty(ref _currentTask, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(CanParse));
                OnPropertyChanged(nameof(CanDownload));
                RefreshCommandStates();
            }
        }
    }

    public bool IsDownloading
    {
        get => _isDownloading;
        set
        {
            if (SetProperty(ref _isDownloading, value))
            {
                OnPropertyChanged(nameof(CanParse));
                OnPropertyChanged(nameof(CanDownload));
                RefreshCommandStates();
            }
        }
    }

    public double DownloadProgress
    {
        get => _downloadProgress;
        set
        {
            if (SetProperty(ref _downloadProgress, value))
            {
                DownloadProgressText = $"{value:F1}%";
            }
        }
    }

    public string DownloadProgressText
    {
        get => _downloadProgressText;
        set => SetProperty(ref _downloadProgressText, value);
    }

    public string DownloadStatus
    {
        get => _downloadStatus;
        set => SetProperty(ref _downloadStatus, value);
    }

    public string DownloadSpeed
    {
        get => _downloadSpeed;
        set => SetProperty(ref _downloadSpeed, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    /// <summary>首页顶部的更新提示正文。</summary>
    public string UpdateNotice
    {
        get => _updateNotice;
        set => SetProperty(ref _updateNotice, value);
    }

    /// <summary>是否正在检测更新。</summary>
    public bool IsCheckingUpdate
    {
        get => _isCheckingUpdate;
        set => SetProperty(ref _isCheckingUpdate, value);
    }

    /// <summary>更新提示的状态，决定是否提供"前往更新"。</summary>
    public EngineUpdateNoticeKind UpdateNoticeKind
    {
        get => _updateNoticeKind;
        set => SetProperty(ref _updateNoticeKind, value);
    }

    /// <summary>是否显示更新提示条。</summary>
    public bool HasUpdateNotice
    {
        get => _hasUpdateNotice;
        set => SetProperty(ref _hasUpdateNotice, value);
    }

    /// <summary>跳转到设置页去更新引擎。</summary>
    public RelayCommand GoToSettingsCommand { get; }

    public string SelectedQuality
    {
        get => _selectedQuality;
        set => SetProperty(ref _selectedQuality, value);
    }

    public bool HasVideoInfo => VideoInfo != null;

    public bool CanParse => !string.IsNullOrWhiteSpace(VideoUrl) && !IsLoading && !IsDownloading;

    public bool CanDownload => VideoInfo != null && !IsLoading && !IsDownloading;

    /// <summary>工作台统计卡：当前下载队列中的任务数</summary>
    public int QueueCount => DownloadListViewModel.Instance.DownloadTasks.Count;

    /// <summary>工作台统计卡：媒体库中已完成的数量</summary>
    public int LibraryCount => _historyService.GetAllHistory().Count;

    /// <summary>工作台统计卡：下载引擎是否就绪</summary>
    public string EngineStatus => _engineService.IsEngineInstalled(Models.EngineType.YtDlp) ? "就绪" : "待更新";

    public ObservableCollection<string> AvailableQualities { get; } = new();

    public AsyncRelayCommand ParseCommand { get; }
    public AsyncRelayCommand DownloadCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ClearCommand { get; }

    private async Task ParseVideoAsync()
    {
        if (string.IsNullOrWhiteSpace(VideoUrl))
            return;

        IsLoading = true;
        ErrorMessage = string.Empty;
        VideoInfo = null;
        AvailableQualities.Clear();

        try
        {
            _cancellationTokenSource = new CancellationTokenSource();
            VideoInfo? info = await _youTubeService.GetVideoInfoAsync(VideoUrl, _cancellationTokenSource.Token);

            if (info != null)
            {
                VideoInfo = info;

                AvailableQualities.Clear();
                AvailableQualities.Add("best");
                foreach (string quality in info.AvailableQualities)
                {
                    AvailableQualities.Add(quality);
                }

                // 默认选最高分辨率（列表已按降序排好），让用户直接看到画质。
                // 注意 SelectedQuality 初值是 "best"，解析后如果仍赋 "best"，
                // SetProperty 因值未变不发通知，ComboBox 在列表 Clear/Add 后丢失选中项，
                // 就会显示空白（展开却有选项）。这里显式通知一次。
                SelectedQuality = info.AvailableQualities.FirstOrDefault() ?? "best";
                OnPropertyChanged(nameof(SelectedQuality));
            }
            else
            {
                ErrorMessage = "无法解析视频信息，请检查URL是否正确。";
            }
        }
        catch (OperationCanceledException)
        {
            // 用户主动取消，不算错误
            ErrorMessage = string.Empty;
            DownloadStatus = "已取消";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"解析失败: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
        }
    }

    private async Task StartDownloadAsync()
    {
        if (VideoInfo == null)
            return;

        IsDownloading = true;
        DownloadProgress = 0;
        ErrorMessage = string.Empty;
        DownloadStatus = "准备下载...";

        try
        {
            string downloadPath = Path.Combine(
                _settingsService.GetDownloadPath(),
                $"{SanitizeFileName(VideoInfo.Title)}.mp4"
            );

            DownloadTask task = new DownloadTask
            {
                VideoUrl = VideoUrl,
                VideoInfo = VideoInfo,
                OutputPath = downloadPath,
                SelectedQuality = SelectedQuality,
                SelectedFormat = "mp4"
            };
            CurrentTask = task;

            // 登记到下载列表，列表页才能看到这次下载
            DownloadListViewModel.Instance.AddTask(task);

            _cancellationTokenSource = new CancellationTokenSource();
            IProgress<DownloadProgressEventArgs> progress = new Progress<DownloadProgressEventArgs>(args =>
            {
                _dispatcherQueue.TryEnqueue(() =>
                {
                    DownloadProgress = args.Progress;
                    DownloadSpeed = args.Speed;
                    DownloadStatus = $"下载中... {args.Progress:F1}%";
                });
            });

            DownloadTask resultTask = await _youTubeService.StartDownloadAsync(task, progress, _cancellationTokenSource.Token);

            if (resultTask.Status == Models.DownloadStatus.Completed)
            {
                DownloadStatus = "下载完成";
                DownloadHistory historyItem = DownloadHistory.FromTask(resultTask);
                await _historyService.AddHistoryAsync(historyItem);
            }
            else if (resultTask.Status == Models.DownloadStatus.Failed)
            {
                ErrorMessage = resultTask.ErrorMessage;
                DownloadStatus = "下载失败";
            }

            // 同步最终状态到下载列表
            DownloadListViewModel.Instance.UpdateTask(resultTask);
        }
        catch (OperationCanceledException)
        {
            // 用户主动取消下载
            DownloadStatus = "已取消";

            if (CurrentTask is not null)
            {
                CurrentTask.Status = Models.DownloadStatus.Cancelled;
                DownloadListViewModel.Instance.UpdateTask(CurrentTask);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"下载失败: {ex.Message}";
            DownloadStatus = "下载失败";

            if (CurrentTask is not null)
            {
                CurrentTask.Status = Models.DownloadStatus.Failed;
                CurrentTask.ErrorMessage = ex.Message;
                DownloadListViewModel.Instance.UpdateTask(CurrentTask);
            }
        }
        finally
        {
            IsDownloading = false;
            _cancellationTokenSource?.Dispose();
            _cancellationTokenSource = null;
        }
    }

    private void CancelDownload()
    {
        _cancellationTokenSource?.Cancel();
        DownloadStatus = "已取消";
        IsDownloading = false;

        if (CurrentTask is not null)
        {
            CurrentTask.Status = Models.DownloadStatus.Cancelled;
            DownloadListViewModel.Instance.UpdateTask(CurrentTask);
        }
    }

    private void Clear()
    {
        VideoUrl = string.Empty;
        VideoInfo = null;
        CurrentTask = null;
        DownloadProgress = 0;
        DownloadStatus = "等待中";
        DownloadSpeed = string.Empty;
        ErrorMessage = string.Empty;
        AvailableQualities.Clear();
        SelectedQuality = "best";
    }

    /// <summary>
    /// 「下载」「取消」的可用状态取自 Command.CanExecute，而 WinUI 只在 CanExecuteChanged
    /// 触发时才会重新求值。解析成功、开始/结束下载后必须主动通知，否则这两个按钮会一直
    /// 停在初始的禁用态：下载按钮初始为灰，解析成功后也不会变亮。
    /// </summary>
    private void RefreshCommandStates()
    {
        DownloadCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
    }

    /// <summary>页面离开时解除服务事件订阅，避免旧实例继续响应造成重复弹窗/泄漏。</summary>
    public void Dispose()
    {
        _youTubeService.DownloadProgress -= OnDownloadProgress;
        _youTubeService.DownloadCompleted -= OnDownloadCompleted;
        _updateService.UpdateAvailableChanged -= OnUpdateAvailableChanged;
        _updateService.CheckingChanged -= OnCheckingChanged;
    }

    /// <summary>
    /// 版本检查结果变化时刷新首页提示条。
    /// 每次进应用都会检查，因此这里始终把结果呈现出来：
    /// 有新版本 → 提示去设置更新；已是最新 → 告知版本号；检查失败 → 说明原因。
    /// </summary>
    private void OnUpdateAvailableChanged(object? sender, EngineUpdateCheckResult result)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (!result.Success)
            {
                // 检查失败属于环境问题（网络不通等），首页不显示任何内容；
                // 需要查看失败原因时可在设置页点"检查更新"。
                UpdateNoticeKind = EngineUpdateNoticeKind.Failed;
                UpdateNotice = string.Empty;
                HasUpdateNotice = false;
                return;
            }

            if (result.HasUpdate)
            {
                UpdateNoticeKind = EngineUpdateNoticeKind.UpdateAvailable;
                UpdateNotice = string.IsNullOrWhiteSpace(result.CurrentVersion)
                    ? $"yt-dlp 最新版本 {result.LatestVersion}，当前未安装"
                    : $"yt-dlp 最新版本 {result.LatestVersion}，当前 {result.CurrentVersion}";
                HasUpdateNotice = true;
                return;
            }

            UpdateNoticeKind = EngineUpdateNoticeKind.Latest;
            UpdateNotice = $"yt-dlp 已是最新版本 ({result.CurrentVersion ?? result.LatestVersion})";
            HasUpdateNotice = true;
        });
    }

    /// <summary>检查进行中时显示一行轻量提示。</summary>
    private void OnCheckingChanged(object? sender, bool isChecking)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            IsCheckingUpdate = isChecking;

            if (isChecking)
            {
                UpdateNotice = "正在检测 yt-dlp 更新…";
                HasUpdateNotice = true;
            }
        });
    }

    /// <summary>跳到设置页，让用户直接更新 yt-dlp。</summary>
    private void GoToSettings()
    {
        MainWindow.Instance?.NavigateToSettings();
    }

    private void OnDownloadProgress(object? sender, DownloadProgressEventArgs e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            DownloadProgress = e.Progress;
            DownloadSpeed = e.Speed;
            DownloadStatus = $"下载中... {e.Progress:F1}%";

            // 同步到下载列表，列表页进度才能实时刷新
            if (CurrentTask is not null)
            {
                CurrentTask.Progress = e.Progress;
                CurrentTask.DownloadSpeed = e.Speed;
                CurrentTask.Eta = e.Eta;
                DownloadListViewModel.Instance.UpdateTask(CurrentTask);
            }
        });
    }

    private void OnDownloadCompleted(object? sender, DownloadCompletedEventArgs e)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            IsDownloading = false;
            if (e.IsSuccess)
            {
                DownloadStatus = "下载完成";
                DownloadProgress = 100;
            }
            else
            {
                ErrorMessage = e.ErrorMessage ?? "下载失败";
                DownloadStatus = "下载失败";
            }
        });
    }

    private static string SanitizeFileName(string fileName)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        return string.Join("_", fileName.Split(invalid, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.');
    }
}