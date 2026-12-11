using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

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
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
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