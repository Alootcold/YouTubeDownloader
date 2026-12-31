using System.IO;
using System.Text;
using Windows.Storage;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

/// <summary>
/// 登录 Cookies 的导入与使用。
/// yt-dlp 只认 Netscape 格式的 cookies.txt：未登录时 YouTube 会对解析请求返回
/// "Sign in to confirm you're not a bot" 校验页，导入后由 --cookies 带上身份。
/// 导入时读取用户选中的文件内容并另存到应用数据目录，原文件可随时移动或删除。
/// </summary>
public class CookieService
{
    private static readonly Lazy<CookieService> _instance = new(() => new CookieService());
    public static CookieService Instance => _instance.Value;

    /// <summary>导入后的 Cookies 文件路径。</summary>
    public string CookieFilePath { get; }

    private CookieService()
    {
        CookieFilePath = Path.Combine(SettingsService.AppDataFolder, "cookies.txt");
    }

    /// <summary>是否已导入 Cookies。</summary>
    public bool HasCookies => File.Exists(CookieFilePath);

    /// <summary>已导入的 Cookie 条数；未导入时为 0。</summary>
    public int CookieCount => HasCookies ? CountCookieEntries(ReadCookieFile()) : 0;

    /// <summary>导入时间；未导入时为 null。</summary>
    public DateTime? CookieImportedAt => HasCookies ? File.GetLastWriteTime(CookieFilePath) : null;

    /// <summary>yt-dlp 的 --cookies 参数；未导入时返回空串。</summary>
    public string GetCookiesArg()
    {
        return HasCookies ? $"--cookies \"{CookieFilePath}\" " : string.Empty;
    }

    /// <summary>
    /// 导入 Cookies 文件。只接受 Netscape 格式（制表符分隔）；格式不符时直接失败，
    /// 避免把一个 yt-dlp 读不了的文件写进应用数据目录。
    /// </summary>
    public async Task<CookieImportResult> ImportAsync(StorageFile file)
    {
        string content;
        try
        {
            using var stream = await file.OpenStreamForReadAsync();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            content = await reader.ReadToEndAsync();
        }
        catch (Exception ex)
        {
            return CookieImportResult.Failed($"无法读取文件：{ex.Message}");
        }

        int count = CountCookieEntries(content);
        if (count == 0)
        {
            return CookieImportResult.Failed("文件里没有可用的 Cookie。请导出 Netscape 格式的 cookies.txt 后再导入。");
        }

        try
        {
            // 先写临时文件再替换，避免复制中途失败留下半个文件
            string tempPath = CookieFilePath + ".new";
            await File.WriteAllTextAsync(tempPath, content, new UTF8Encoding(false));
            File.Move(tempPath, CookieFilePath, true);
        }
        catch (Exception ex)
        {
            return CookieImportResult.Failed($"保存失败：{ex.Message}");
        }

        return CookieImportResult.Succeeded(count);
    }

    /// <summary>清除已导入的 Cookies。</summary>
    public void Clear()
    {
        if (File.Exists(CookieFilePath))
            File.Delete(CookieFilePath);
    }

    private string ReadCookieFile()
    {
        try
        {
            return File.ReadAllText(CookieFilePath);
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 统计 Netscape 格式的 Cookie 条数。
    /// 每条记录至少 6 个制表符分隔字段：域名 / 子域 / 路径 / 安全 / 过期 / 名称 / 值。
    /// 以 # 开头的行是注释，但 #HttpOnly_ 前缀是域名的一部分，不能当注释跳过。
    /// </summary>
    private static int CountCookieEntries(string content)
    {
        int count = 0;

        foreach (string raw in content.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
                continue;

            if (line.StartsWith("#HttpOnly_", StringComparison.OrdinalIgnoreCase))
            {
                line = line["#HttpOnly_".Length..];
            }
            else if (line.StartsWith('#'))
            {
                continue;
            }

            string[] fields = line.Split('\t');
            if (fields.Length >= 6 && !string.IsNullOrWhiteSpace(fields[0]))
                count++;
        }

        return count;
    }
}
