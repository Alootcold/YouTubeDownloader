namespace YouTubeDownloader.Models;

/// <summary>导入登录 Cookies 的结果。</summary>
public class CookieImportResult
{
    private CookieImportResult(bool success, int count, string? errorMessage)
    {
        Success = success;
        Count = count;
        ErrorMessage = errorMessage;
    }

    /// <summary>是否导入成功。</summary>
    public bool Success { get; }

    /// <summary>导入的 Cookie 条数。</summary>
    public int Count { get; }

    /// <summary>失败原因。</summary>
    public string? ErrorMessage { get; }

    public static CookieImportResult Succeeded(int count) => new(true, count, null);

    public static CookieImportResult Failed(string errorMessage) => new(false, 0, errorMessage);
}
