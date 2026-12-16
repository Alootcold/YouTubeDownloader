using Microsoft.UI.Xaml.Controls;
using YouTubeDownloader.Services;
using YouTubeDownloader.ViewModels;

namespace YouTubeDownloader.Views;

public sealed partial class HomePage : Page
{
    public HomePage()
    {
        this.InitializeComponent();
        this.DataContext = new HomeViewModel();

        // 每次进入首页都检查一次 yt-dlp 更新。
        // 服务内部用信号量合并并发调用，并有节流窗口，不会频繁打网络请求。
        _ = EngineUpdateService.Instance.CheckYtDlpAsync();

        Unloaded += (_, _) => (DataContext as IDisposable)?.Dispose();
    }
}
