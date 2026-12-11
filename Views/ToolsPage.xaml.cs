using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YouTubeDownloader.ViewModels;

namespace YouTubeDownloader.Views;

public sealed partial class ToolsPage : Page
{
    private readonly ToolsViewModel _viewModel;

    public ToolsPage()
    {
        this.InitializeComponent();
        _viewModel = new ToolsViewModel();
        this.DataContext = _viewModel;
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 日志持续追加时自动滚到底部，让最新输出始终可见
        if (e.PropertyName == nameof(ToolsViewModel.ConvertLog))
            ScrollToBottom(ConvertLogScroll);
        else if (e.PropertyName == nameof(ToolsViewModel.ScriptOutput))
            ScrollToBottom(ScriptOutputScroll);
    }

    private static void ScrollToBottom(ScrollViewer scrollViewer)
    {
        scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight, null, false);
    }

    private void ToolCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.Tag is string tag)
        {
            ToolGrid.Visibility = Visibility.Collapsed;
            BackButton.Visibility = Visibility.Visible;

            MediaInfoWorkspace.Visibility = tag == "MediaInfo" ? Visibility.Visible : Visibility.Collapsed;
            ConvertWorkspace.Visibility = tag == "Convert" ? Visibility.Visible : Visibility.Collapsed;
            ScriptWorkspace.Visibility = tag == "Script" ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        ToolGrid.Visibility = Visibility.Visible;
        BackButton.Visibility = Visibility.Collapsed;
        MediaInfoWorkspace.Visibility = Visibility.Collapsed;
        ConvertWorkspace.Visibility = Visibility.Collapsed;
        ScriptWorkspace.Visibility = Visibility.Collapsed;
    }
}
