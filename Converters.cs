using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using System;
using System.Globalization;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader;

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is bool boolValue)
        {
            return boolValue ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        if (value is Visibility visibility)
        {
            return visibility == Visibility.Visible;
        }
        return false;
    }
}

public class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is bool boolValue)
        {
            return !boolValue;
        }
        return true;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        if (value is bool boolValue)
        {
            return !boolValue;
        }
        return false;
    }
}

public class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is string str)
        {
            return string.IsNullOrEmpty(str) ? Visibility.Collapsed : Visibility.Visible;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        throw new NotImplementedException();
    }
}

public class ZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is int count)
        {
            return count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        throw new NotImplementedException();
    }
}

public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is bool boolValue)
        {
            return boolValue ? Visibility.Collapsed : Visibility.Visible;
        }
        return Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        if (value is Visibility visibility)
        {
            return visibility != Visibility.Visible;
        }
        return false;
    }
}

/// <summary>下载状态 → 中文文案。</summary>
public class DownloadStatusTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is DownloadStatus status)
        {
            return status switch
            {
                DownloadStatus.Waiting => "等待中",
                DownloadStatus.Downloading => "下载中",
                DownloadStatus.Paused => "已暂停",
                DownloadStatus.Completed => "已完成",
                DownloadStatus.Failed => "失败",
                DownloadStatus.Cancelled => "已取消",
                _ => "未知"
            };
        }
        return string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        throw new NotImplementedException();
    }
}

/// <summary>下载状态 → 状态点颜色（取自主题令牌，不写死色值）。</summary>
public class DownloadStatusBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        string key = value is DownloadStatus status
            ? status switch
            {
                DownloadStatus.Waiting => "TextTertiaryBrush",
                DownloadStatus.Downloading => "BrandBrush",
                DownloadStatus.Paused => "WarningBrush",
                DownloadStatus.Completed => "SuccessBrush",
                DownloadStatus.Failed => "DangerBrush",
                DownloadStatus.Cancelled => "TextTertiaryBrush",
                _ => "TextTertiaryBrush"
            }
            : "TextTertiaryBrush";

        if (Application.Current?.Resources is { } resources
            && resources.TryGetValue(key, out var resource)
            && resource is Microsoft.UI.Xaml.Media.Brush brush)
        {
            return brush;
        }

        // 兜底为中性色：返回 null 会让绑定该画刷的属性整个不显示
        return new Microsoft.UI.Xaml.Media.SolidColorBrush(
            Windows.UI.Color.FromArgb(0xFF, 0x7E, 0x7F, 0x92));
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        throw new NotImplementedException();
    }
}

/// <summary>字节数 → 可读体积（如 12.4 MB）。</summary>
public class FileSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is long bytes)
        {
            return bytes > 0 ? MediaInfo.FormatSize(bytes) : "-";
        }
        if (value is int size)
        {
            return size > 0 ? MediaInfo.FormatSize(size) : "-";
        }
        return "-";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        throw new NotImplementedException();
    }
}

/// <summary>播放量 → 中文习惯的紧凑写法（12.3 万 / 1.2 亿）。</summary>
public class ViewCountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        long count = value switch
        {
            long l => l,
            int i => i,
            _ => 0L
        };

        if (count <= 0)
        {
            return "暂无播放数据";
        }

        if (count >= 100_000_000)
        {
            return $"{count / 100_000_000.0:0.#} 亿次播放";
        }

        if (count >= 10_000)
        {
            return $"{count / 10_000.0:0.#} 万次播放";
        }

        return $"{count.ToString("N0", CultureInfo.CurrentCulture)} 次播放";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        throw new NotImplementedException();
    }
}

/// <summary>yt-dlp 的 upload_date（yyyyMMdd）→ yyyy-MM-dd；无法识别时原样返回。</summary>
public class UploadDateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is string raw
            && raw.Length == 8
            && DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date))
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return value as string ?? string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        throw new NotImplementedException();
    }
}


public class UpdateAvailableToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string culture)
    {
        if (value is EngineUpdateNoticeKind kind)
            return kind == EngineUpdateNoticeKind.UpdateAvailable ? Visibility.Visible : Visibility.Collapsed;
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string culture)
    {
        return Visibility.Collapsed;
    }
}
