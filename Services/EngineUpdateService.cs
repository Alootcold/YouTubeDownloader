using System.Text.Json;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

/// <summary>一次版本检查的结果。</summary>
public class EngineUpdateCheckResult
{
    public bool Success { get; init; }
    public bool HasUpdate { get; init; }
    public string? CurrentVersion { get; init; }
    public string? LatestVersion { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// yt-dlp 版本检查服务（单例）。
/// 负责查询 GitHub 上的最新发布版本，并与本地已安装版本比对。
/// 设置页与首页共用这一份状态，保证两边显示同步。
/// </summary>
public class EngineUpdateService
{
    private static readonly Lazy<EngineUpdateService> _instance = new(() => new EngineUpdateService());
    public static EngineUpdateService Instance => _instance.Value;

    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>检查结果发生变化时触发（设置页与首页据此刷新）。</summary>
    public event EventHandler<EngineUpdateCheckResult>? UpdateAvailableChanged;

    /// <summary>检查进行中状态变化时触发（首页用来显示"正在检测更新…"）。</summary>
    public event EventHandler<bool>? CheckingChanged;

    /// <summary>当前是否正在检查。</summary>
    public bool IsChecking { get; private set; }

    /// <summary>最近一次检查结果，首页与设置页共享。</summary>
    public EngineUpdateCheckResult? LastResult { get; private set; }

    /// <summary>上次检查完成的时间，用于节流。</summary>
    private DateTime _lastCheckedAt = DateTime.MinValue;

    /// <summary>节流窗口：这段时间内不重复发起网络请求。</summary>
    private static readonly TimeSpan ThrottleWindow = TimeSpan.FromMinutes(2);

    /// <summary>是否允许立即发起检查（跳过节流）。</summary>
    private bool _forceNextCheck;

    /// <summary>强制下一次检查必须真正发起网络请求。</summary>
    public void ForceNextCheck() => _forceNextCheck = true;

    /// <summary>当前是否有可用更新。</summary>
    public bool HasUpdate => LastResult is { Success: true, HasUpdate: true };

    /// <summary>最近一次检查到的最新版本号。</summary>
    public string? LatestVersion => LastResult?.LatestVersion;

    private EngineUpdateService()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("VideoKeep/2.1");
    }

    /// <summary>
    /// 检查 yt-dlp 是否有新版本。
    /// 并发调用会被合并，只发一次网络请求。
    /// </summary>
    public async Task<EngineUpdateCheckResult> CheckYtDlpAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            // 节流：短时间内已经查过就直接复用结果，不重复打网络
            if (!_forceNextCheck &&
                LastResult is not null &&
                DateTime.Now - _lastCheckedAt < ThrottleWindow)
            {
                return LastResult;
            }

            _forceNextCheck = false;

            SetChecking(true);
            string? latest = await FetchLatestYtDlpVersionAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(latest))
            {
                var failed = new EngineUpdateCheckResult
                {
                    Success = false,
                    ErrorMessage = "无法获取 yt-dlp 最新版本信息"
                };
                LastResult = failed;
                UpdateAvailableChanged?.Invoke(this, failed);
                return failed;
            }

            string? current = await DownloadEngineService.Instance.GetEngineVersionAsync(EngineType.YtDlp);

            var result = new EngineUpdateCheckResult
            {
                Success = true,
                CurrentVersion = current,
                LatestVersion = latest,
                HasUpdate = IsNewerVersion(latest, current)
            };

            LastResult = result;
            _lastCheckedAt = DateTime.Now;
            UpdateAvailableChanged?.Invoke(this, result);
            return result;
        }
        catch (Exception ex)
        {
            var failed = new EngineUpdateCheckResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
            LastResult = failed;
            _lastCheckedAt = DateTime.Now;
            UpdateAvailableChanged?.Invoke(this, failed);
            return failed;
        }
        finally
        {
            SetChecking(false);
            _gate.Release();
        }
    }

    /// <summary>更新检查中状态并广播。</summary>
    private void SetChecking(bool value)
    {
        if (IsChecking == value)
            return;

        IsChecking = value;
        CheckingChanged?.Invoke(this, value);
    }

    /// <summary>重新读取本地版本并刷新状态（引擎更新完成后调用）。</summary>
    public async Task RefreshLocalStateAsync()
    {
        if (LastResult is not { Success: true })
            return;

        string? current = await DownloadEngineService.Instance.GetEngineVersionAsync(EngineType.YtDlp);

        var result = new EngineUpdateCheckResult
        {
            Success = true,
            CurrentVersion = current,
            LatestVersion = LastResult.LatestVersion,
            HasUpdate = IsNewerVersion(LastResult.LatestVersion, current)
        };

        LastResult = result;
        UpdateAvailableChanged?.Invoke(this, result);
    }

    /// <summary>
    /// 查询 GitHub 最新 release 的 tag（形如 2025.09.26）。
    /// 用 releases/latest 的重定向地址解析，避免依赖 API 的速率限制。
    /// </summary>
    private async Task<string?> FetchLatestYtDlpVersionAsync(CancellationToken cancellationToken)
    {
        const string url = "https://github.com/yt-dlp/yt-dlp/releases/latest";

        // 只读响应头即可拿到重定向后的地址，不必下载页面内容
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await _httpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            // 跟随重定向后，最终地址里就是 tag
            string? finalUrl = response.RequestMessage?.RequestUri?.ToString();
            if (!string.IsNullOrWhiteSpace(finalUrl))
            {
                string tag = finalUrl.TrimEnd('/').Split('/').Last();
                if (tag.Length > 0 && !tag.Contains('?'))
                    return tag.StartsWith('v') ? tag[1..] : tag;
            }
        }

        // 拿不到时退回 GitHub API
        const string api = "https://api.github.com/repos/yt-dlp/yt-dlp/releases/latest";
        using var apiRequest = new HttpRequestMessage(HttpMethod.Get, api);
        using var apiResponse = await _httpClient.SendAsync(apiRequest, cancellationToken);
        if (!apiResponse.IsSuccessStatusCode)
            return null;

        string json = await apiResponse.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("tag_name", out var tagElement))
        {
            string tag = tagElement.GetString() ?? string.Empty;
            return tag.StartsWith('v') ? tag[1..] : tag;
        }

        return null;
    }

    /// <summary>
    /// 比较版本号。yt-dlp 使用日期版本（2025.09.26），按字符串比较即可；
    /// 本地未安装时一律视为有新版本。
    /// </summary>
    private static bool IsNewerVersion(string? latest, string? current)
    {
        if (string.IsNullOrWhiteSpace(latest))
            return false;

        if (string.IsNullOrWhiteSpace(current))
            return true;

        return string.CompareOrdinal(latest, current) > 0;
    }
}
