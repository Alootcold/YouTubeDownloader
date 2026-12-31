using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Microsoft.UI.Dispatching;

namespace YouTubeDownloader.Models;

public enum DownloadStatus
{
    Waiting,
    Downloading,
    Paused,
    Completed,
    Failed,
    Cancelled
}

public class DownloadTask : INotifyPropertyChanged
{
    /// <summary>
    /// 下载进度由 yt-dlp 的后台线程推送，而这个任务对象会被下载列表页直接绑定。
    /// 属性变更通知必须回到 UI 线程再发出去：跨线程触发绑定更新会抛
    /// COMException（No such interface supported），持续刷屏后还会让
    /// Microsoft.UI.Xaml.dll 触发访问冲突（0xc0000005）而崩溃。
    /// 任务在 UI 线程创建，这里捕获的就是 UI 线程的调度队列。
    /// </summary>
    private readonly DispatcherQueue? _dispatcherQueue = DispatcherQueue.GetForCurrentThread();

    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString();

    [JsonPropertyName("videoUrl")]
    public string VideoUrl { get; set; } = string.Empty;

    [JsonPropertyName("videoInfo")]
    public VideoInfo? VideoInfo { get; set; }

    private DownloadStatus _status = DownloadStatus.Waiting;

    [JsonPropertyName("status")]
    public DownloadStatus Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    private double _progress;

    [JsonPropertyName("progress")]
    public double Progress
    {
        get => _progress;
        set
        {
            if (SetProperty(ref _progress, value))
            {
                OnPropertyChanged(nameof(ProgressText));
            }
        }
    }

    [JsonIgnore]
    public string ProgressText => $"{Progress:F1}%";

    [JsonPropertyName("downloadedBytes")]
    public long DownloadedBytes { get; set; }

    [JsonPropertyName("totalBytes")]
    public long TotalBytes { get; set; }

    private string _downloadSpeed = string.Empty;

    [JsonIgnore]
    public string DownloadSpeed
    {
        get => _downloadSpeed;
        set => SetProperty(ref _downloadSpeed, value);
    }

    private string _eta = string.Empty;

    [JsonIgnore]
    public string Eta
    {
        get => _eta;
        set => SetProperty(ref _eta, value);
    }

    [JsonPropertyName("outputPath")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("selectedFormat")]
    public string SelectedFormat { get; set; } = string.Empty;

    [JsonPropertyName("selectedQuality")]
    public string SelectedQuality { get; set; } = string.Empty;

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [JsonPropertyName("startedAt")]
    public DateTime? StartedAt { get; set; }

    [JsonPropertyName("completedAt")]
    public DateTime? CompletedAt { get; set; }

    [JsonPropertyName("errorMessage")]
    public string ErrorMessage { get; set; } = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        var handler = PropertyChanged;
        if (handler == null)
            return;

        var args = new PropertyChangedEventArgs(propertyName);

        // 后台线程（yt-dlp 的输出回调）改属性时，通知必须回到 UI 线程再发。
        // 直接在后台线程发，WinUI 的绑定会跨线程更新 TextBlock / ProgressBar，
        // 抛 COMException（No such interface supported），持续刷屏后
        // Microsoft.UI.Xaml.dll 会访问冲突崩溃。
        if (_dispatcherQueue is { HasThreadAccess: false })
        {
            _dispatcherQueue.TryEnqueue(() => handler.Invoke(this, args));
            return;
        }

        handler.Invoke(this, args);
    }

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}