using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YouTubeDownloader.Models;
using YouTubeDownloader.ViewModels;

namespace YouTubeDownloader.Views;

public sealed partial class DownloadListPage : Page
{
    private readonly DownloadListViewModel _viewModel;

    public DownloadListPage()
    {
        this.InitializeComponent();

        // 使用共享实例，保证与首页发起的下载任务同属一份数据
        _viewModel = DownloadListViewModel.Instance;
        this.DataContext = _viewModel;
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is DownloadTask task)
        {
            _viewModel.PauseCommand.Execute(task);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is DownloadTask task)
        {
            _viewModel.CancelCommand.Execute(task);
        }
    }
}
