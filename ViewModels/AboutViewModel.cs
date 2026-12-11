namespace YouTubeDownloader.ViewModels;

public class AboutViewModel : ViewModelBase
{
    public AboutViewModel()
    {
        AppName = "VideoKeep";
        Version = "2.1.0";
        Description = "简洁高效的视频下载工具，内置 ffmpeg 与 Deno 引擎，支持下载、转码与媒体信息查看。";
        Copyright = "© 2026 VideoKeep";
        License = "MIT License";
    }

    public string AppName { get; }
    public string Version { get; }
    public string Description { get; }
    public string Copyright { get; }
    public string License { get; }

    public string[] Features { get; } = new[]
    {
        "支持 YouTube 视频下载，自动合并音视频流",
        "多种画质选择，支持最高 4K 清晰度",
        "内置 ffmpeg 引擎，可转码、提取音轨",
        "内置 Deno 引擎，可直接运行 TypeScript 脚本",
        "媒体信息查看：分辨率、码率、编码格式",
        "下载历史管理，一键定位文件",
        "深色现代化界面"
    };
}