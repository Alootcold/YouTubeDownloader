using System.IO;
using System.Text.Json;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public class SettingsService
{
    private static readonly Lazy<SettingsService> _instance = new(() => new SettingsService());
    public static SettingsService Instance => _instance.Value;

    private readonly string _settingsFile;
    private AppSettings _settings = new();

    /// <summary>应用数据目录：设置文件与登录 Cookies 都存放在此。</summary>
    public static string AppDataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YouTubeDownloader");

    public event EventHandler<AppSettings>? SettingsChanged;

    private SettingsService()
    {
        if (!Directory.Exists(AppDataFolder))
            Directory.CreateDirectory(AppDataFolder);

        _settingsFile = Path.Combine(AppDataFolder, "settings.json");
        LoadSettings();
    }

    private void LoadSettings()
    {
        if (!File.Exists(_settingsFile))
        {
            _settings = new AppSettings();
            return;
        }

        try
        {
            var json = File.ReadAllText(_settingsFile);
            _settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            _settings = new AppSettings();
        }
    }

    public async Task SaveSettingsAsync()
    {
        var json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_settingsFile, json);
        SettingsChanged?.Invoke(this, _settings);
    }

    public AppSettings GetSettings()
    {
        return _settings;
    }

    public async Task UpdateSettingsAsync(Action<AppSettings> updateAction)
    {
        updateAction(_settings);
        await SaveSettingsAsync();
    }

    public string GetDownloadPath()
    {
        if (string.IsNullOrEmpty(_settings.DownloadPath))
        {
            _settings.DownloadPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "YouTubeDownloader");
        }
        return _settings.DownloadPath;
    }

    public async Task SetDownloadPathAsync(string path)
    {
        _settings.DownloadPath = path;
        await SaveSettingsAsync();
    }

    public string GetConvertPath()
    {
        if (string.IsNullOrEmpty(_settings.ConvertPath))
        {
            _settings.ConvertPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "VideoKeep", "Converted");
        }
        return _settings.ConvertPath;
    }

    public async Task SetConvertPathAsync(string path)
    {
        _settings.ConvertPath = path;
        await SaveSettingsAsync();
    }
}