using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public class DownloadListViewModel : ViewModelBase
{
    private static readonly Lazy<DownloadListViewModel> _instance = new(() => new DownloadListViewModel());

    /// <summary>
    /// 全局共享实例：首页发起下载时把任务登记到这里，
    /// 下载列表页才能看到真实任务（否则该页永远是空的）。
    /// </summary>
    public static DownloadListViewModel Instance => _instance.Value;

    private readonly YouTubeService _youTubeService;
    private readonly HistoryService _historyService;
    private readonly DispatcherQueue _dispatcherQueue;

    public DownloadListViewModel()
    {
        _youTubeService = YouTubeService.Instance;
        _historyService = HistoryService.Instance;
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

        PauseCommand = new RelayCommand(PauseTask, CanPauseTask);
        ResumeCommand = new RelayCommand(ResumeTask, CanResumeTask);
        CancelCommand = new RelayCommand(CancelTask, CanCancelTask);
        RemoveCommand = new RelayCommand(RemoveTask);
    }

    public ObservableCollection<DownloadTask> DownloadTasks { get; } = new();

    public RelayCommand PauseCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand RemoveCommand { get; }

    private bool _isEmpty = true;
    public bool IsEmpty
    {
        get => _isEmpty;
        private set => SetProperty(ref _isEmpty, value);
    }

    private DownloadTask? _selectedTask;
    public DownloadTask? SelectedTask
    {
        get => _selectedTask;
        set => SetProperty(ref _selectedTask, value);
    }

    public void AddTask(DownloadTask task)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            DownloadTasks.Add(task);
            IsEmpty = DownloadTasks.Count == 0;
        });
    }

    public void RemoveTask(object? parameter)
    {
        if (parameter is DownloadTask task)
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                DownloadTasks.Remove(task);
                IsEmpty = DownloadTasks.Count == 0;
            });
        }
    }

    public void UpdateTask(DownloadTask task)
    {
        _dispatcherQueue.TryEnqueue(() =>
        {
            var existing = DownloadTasks.FirstOrDefault(t => t.Id == task.Id);
            if (existing == null)
            {
                return;
            }

            // DownloadTask 已实现属性变更通知，原地同步即可让列表实时刷新，
            // 不必替换集合项（替换会丢失选中态并打断滚动位置）
            existing.Status = task.Status;
            existing.Progress = task.Progress;
            existing.DownloadSpeed = task.DownloadSpeed;
            existing.Eta = task.Eta;
            existing.OutputPath = task.OutputPath;
            existing.ErrorMessage = task.ErrorMessage;
        });
    }

    private void PauseTask(object? parameter)
    {
        if (parameter is DownloadTask task)
        {
            task.Status = DownloadStatus.Paused;
            UpdateTask(task);
        }
    }

    private bool CanPauseTask(object? parameter)
    {
        return parameter is DownloadTask task && task.Status == DownloadStatus.Downloading;
    }

    private void ResumeTask(object? parameter)
    {
        if (parameter is DownloadTask task)
        {
            task.Status = DownloadStatus.Downloading;
            UpdateTask(task);
        }
    }

    private bool CanResumeTask(object? parameter)
    {
        return parameter is DownloadTask task && task.Status == DownloadStatus.Paused;
    }

    private void CancelTask(object? parameter)
    {
        if (parameter is DownloadTask task)
        {
            _youTubeService.CancelDownload(task.Id);
            task.Status = DownloadStatus.Cancelled;
            UpdateTask(task);
        }
    }

    private bool CanCancelTask(object? parameter)
    {
        return parameter is DownloadTask task &&
               (task.Status == DownloadStatus.Downloading || task.Status == DownloadStatus.Waiting);
    }
}