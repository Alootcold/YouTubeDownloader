using System.Diagnostics;
using System.Text;
using System.Text.Json;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

/// <summary>
/// 实用工具的服务层：封装对 ffmpeg / ffprobe / deno 三个引擎的调用。
/// </summary>
public class ToolService
{
    private static readonly Lazy<ToolService> _instance = new(() => new ToolService());
    public static ToolService Instance => _instance.Value;

    private readonly DownloadEngineService _engineService;

    public ToolService()
    {
        _engineService = DownloadEngineService.Instance;
    }

    public bool IsFfmpegAvailable => _engineService.IsEngineInstalled(EngineType.Ffmpeg);
    public bool IsFfprobeAvailable => _engineService.IsFfprobeInstalled();
    public bool IsDenoAvailable => _engineService.IsEngineInstalled(EngineType.Deno);

    public string GetFfmpegPath() => _engineService.GetEnginePath(EngineType.Ffmpeg);
    public string GetFfprobePath() => _engineService.GetFfprobePath();
    public string GetDenoPath() => _engineService.GetEnginePath(EngineType.Deno);

    /// <summary>用 ffprobe 读取媒体信息（时长、分辨率、编码、码率等）。</summary>
    public async Task<MediaInfo?> ProbeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!IsFfprobeAvailable)
            return null;

        try
        {
            var args = $"-v quiet -print_format json -show_format -show_streams \"{filePath}\"";
            var result = await RunProcessAsync(GetFfprobePath(), args, null, cancellationToken);

            if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.Output))
                return null;

            using var doc = JsonDocument.Parse(result.Output);
            var root = doc.RootElement;

            var info = new MediaInfo();

            if (root.TryGetProperty("format", out var format))
            {
                info.Duration = ReadDouble(format, "duration");
                info.Bitrate = ReadLong(format, "bit_rate");
                info.FormatName = ReadString(format, "format_name");
                info.Size = ReadLong(format, "size");
            }

            if (root.TryGetProperty("streams", out var streams))
            {
                foreach (var stream in streams.EnumerateArray())
                {
                    var codecType = ReadString(stream, "codec_type");

                    if (codecType == "video" && !info.HasVideo)
                    {
                        info.HasVideo = true;
                        info.VideoCodec = ReadString(stream, "codec_name");
                        info.Width = ReadInt(stream, "width");
                        info.Height = ReadInt(stream, "height");
                        info.VideoBitrate = ReadLong(stream, "bit_rate");
                        info.FrameRate = ParseFrameRate(ReadString(stream, "r_frame_rate"));
                    }
                    else if (codecType == "audio" && !info.HasAudio)
                    {
                        info.HasAudio = true;
                        info.AudioCodec = ReadString(stream, "codec_name");
                        info.AudioBitrate = ReadLong(stream, "bit_rate");
                        info.SampleRate = ReadInt(stream, "sample_rate");
                        info.Channels = ReadInt(stream, "channels");
                    }
                }
            }

            return info;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 执行一条 ffmpeg 命令，实时回传日志与进度。
    /// </summary>
    public async Task<ProcessResult> RunFfmpegAsync(
        string arguments,
        IProgress<string>? log = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsFfmpegAvailable)
            return ProcessResult.Failed("ffmpeg 引擎不可用，请确认应用安装完整。");

        // 总时长直接从 ffmpeg 输出的 Duration: 行解析，不依赖 ffprobe 或媒体信息页
        double totalSeconds = 0;

        var result = await RunProcessAsync(
            GetFfmpegPath(),
            arguments,
            line =>
            {
                log?.Report(line);

                if (totalSeconds <= 0)
                {
                    var duration = ParseFfmpegDuration(line);
                    if (duration.HasValue)
                        totalSeconds = duration.Value;
                }

                var seconds = ParseFfmpegProgress(line);
                if (seconds.HasValue && totalSeconds > 0)
                    progress?.Report(Math.Min(100, seconds.Value / totalSeconds * 100));
            },
            cancellationToken);

        if (result.ExitCode != 0 && string.IsNullOrWhiteSpace(result.Error))
        {
            return ProcessResult.Failed("ffmpeg 执行失败，未返回错误信息。");
        }

        return result;
    }

    /// <summary>执行一条 deno 命令（脚本运行器）。</summary>
    public async Task<ProcessResult> RunDenoAsync(
        string arguments,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsDenoAvailable)
            return ProcessResult.Failed("Deno 引擎不可用，请确认应用安装完整。");

        return await RunProcessAsync(
            GetDenoPath(),
            arguments,
            line => log?.Report(line),
            cancellationToken);
    }

    /// <summary>解析 ffmpeg 输出中的 "Duration: 00:04:07.50" 得到总秒数。</summary>
    private static double? ParseFfmpegDuration(string line)
    {
        var idx = line.IndexOf("Duration:", StringComparison.Ordinal);
        if (idx < 0)
            return null;

        var start = idx + 9;
        var end = line.IndexOf(',', start);
        if (end < 0)
            end = line.Length;

        var text = line[start..end].Trim();
        var parts = text.Split(':');
        if (parts.Length != 3 ||
            !double.TryParse(parts[0], out var h) ||
            !double.TryParse(parts[1], out var m) ||
            !double.TryParse(parts[2], out var s))
            return null;

        var total = h * 3600 + m * 60 + s;
        return total > 0 ? total : null;
    }

    /// <summary>ffmpeg 的进度行形如 "frame= 100 fps=25 ... time=00:00:04.00"，解析出已处理秒数。</summary>
    private static double? ParseFfmpegProgress(string line)
    {
        var idx = line.IndexOf("time=", StringComparison.Ordinal);
        if (idx < 0)
            return null;

        var start = idx + 5;
        var end = line.IndexOf(' ', start);
        if (end < 0)
            end = line.Length;

        var timeText = line[start..end].Trim();
        if (string.IsNullOrEmpty(timeText) || timeText == "N/A")
            return null;

        var parts = timeText.Split(':');
        if (parts.Length != 3)
            return null;

        if (!double.TryParse(parts[0], out var hours) ||
            !double.TryParse(parts[1], out var minutes) ||
            !double.TryParse(parts[2], out var seconds))
            return null;

        return hours * 3600 + minutes * 60 + seconds;
    }

    private async Task<ProcessResult> RunProcessAsync(
        string fileName,
        string arguments,
        Action<string>? onLine,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (stdout) stdout.AppendLine(e.Data);
            onLine?.Invoke(e.Data);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (stderr) stderr.AppendLine(e.Data);
            onLine?.Invoke(e.Data);
        };

        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                return ProcessResult.Cancelled();
            }
        }
        catch (Exception ex)
        {
            return ProcessResult.Failed(ex.Message);
        }

        string outText, errText;
        lock (stdout) outText = stdout.ToString();
        lock (stderr) errText = stderr.ToString();

        return new ProcessResult
        {
            ExitCode = process.ExitCode,
            Output = outText.Trim(),
            Error = errText.Trim()
        };
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                process.WaitForExit(5000);
            }
        }
        catch
        {
        }
    }

    private static string ReadString(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var prop) && prop.ValueKind != JsonValueKind.Null)
        {
            return prop.GetString() ?? string.Empty;
        }
        return string.Empty;
    }

    private static double ReadDouble(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d))
                return d;
            if (prop.ValueKind == JsonValueKind.String && double.TryParse(prop.GetString(), out var s))
                return s;
        }
        return 0;
    }

    private static long ReadLong(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var l))
                return l;
            if (prop.ValueKind == JsonValueKind.String && long.TryParse(prop.GetString(), out var s))
                return s;
        }
        return 0;
    }

    private static int ReadInt(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var i))
                return i;
            if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out var s))
                return s;
        }
        return 0;
    }

    private static string ParseFrameRate(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        var parts = value.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], out var num) &&
            double.TryParse(parts[1], out var den) && den != 0)
        {
            return $"{num / den:0.##} fps";
        }

        return value;
    }
}

public class ProcessResult
{
    public int ExitCode { get; init; }
    public string Output { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
    public bool IsCancelled { get; init; }
    public bool IsSuccess => ExitCode == 0 && !IsCancelled;

    public static ProcessResult Cancelled() => new() { ExitCode = -1, IsCancelled = true };

    public static ProcessResult Failed(string message) => new() { ExitCode = -1, Error = message };
}

public class MediaInfo
{
    public bool HasVideo { get; set; }
    public bool HasAudio { get; set; }
    public string VideoCodec { get; set; } = string.Empty;
    public string AudioCodec { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public long VideoBitrate { get; set; }
    public long AudioBitrate { get; set; }
    public long Bitrate { get; set; }
    public long Size { get; set; }
    public double Duration { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public string FrameRate { get; set; } = string.Empty;
    public string FormatName { get; set; } = string.Empty;

    public string Resolution => HasVideo ? $"{Width}x{Height}" : "-";
    public string DurationText
    {
        get
        {
            var total = TimeSpan.FromSeconds(Duration);
            return total.TotalHours >= 1
                ? $"{(int)total.TotalHours:D2}:{total.Minutes:D2}:{total.Seconds:D2}"
                : $"{total.Minutes:D2}:{total.Seconds:D2}";
        }
    }

    public string SizeText => Size > 0 ? FormatSize(Size) : "-";
    public string BitrateText => Bitrate > 0 ? $"{Bitrate / 1000} kbps" : "-";
    public string VideoBitrateText => VideoBitrate > 0 ? $"{VideoBitrate / 1000} kbps" : "-";
    public string AudioBitrateText => AudioBitrate > 0 ? $"{AudioBitrate / 1000} kbps" : "-";
    public string SampleRateText => SampleRate > 0 ? $"{SampleRate} Hz" : "-";
    public string ChannelText => Channels > 0 ? (Channels == 2 ? "立体声" : $"{Channels} 声道") : "-";

    public static string FormatSize(long bytes)
    {
        double size = bytes;
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int index = 0;
        while (size >= 1024 && index < units.Length - 1)
        {
            size /= 1024;
            index++;
        }
        return $"{size:0.##} {units[index]}";
    }
}
