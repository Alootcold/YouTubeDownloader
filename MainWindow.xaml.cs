using AnimationImage;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using WinRT.Interop;

namespace YouTubeDownloader;

public sealed partial class MainWindow : Window
{
    private static MainWindow? _instance;
    public static MainWindow? Instance => _instance;

    private bool _navReady;

    public MainWindow()
    {
        _instance = this;
        InitializeComponent();
        ConfigureTitleBar();
    }

    /// <summary>
    /// 内容延伸到标题栏，用独立的 TitleBarHost 作拖拽区，并定制右上系统按钮配色。
    /// </summary>
    private void ConfigureTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarHost);

        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            WindowId windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
            AppWindow? appWindow = AppWindow.GetFromWindowId(windowId);
            if (appWindow is null)
                return;

            AppWindowTitleBar titleBar = appWindow.TitleBar;
            titleBar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            titleBar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            titleBar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(0xFF, 0xF5, 0xF5, 0xF7);
            titleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(0x99, 0xA1, 0xA1, 0xB0);
            titleBar.ButtonHoverForegroundColor = Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonPressedForegroundColor = Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
        }
        catch (Exception)
        {
            // Windows 10 上标题栏定制 API 支持有限，失败时退回默认标题栏
        }
    }

    private void RootNav_Loaded(object sender, RoutedEventArgs e)
    {
        // 默认收起，并选中首页
        RootNav.IsPaneOpen = false;
        _navReady = true;
        RootNav.SelectedItem = NavHome;

        SetupLottieIcons();
    }

    /// <summary>
    /// 用第三方 Lottie 动画图标（Generative Icons 开源库，MIT 许可）替换侧栏静态图标。
    /// 动画通过 AnimationImage 附加到 FontIcon 上，平时停在静止帧，悬停或点击时播放一次。
    /// </summary>
    private void SetupLottieIcons()
    {
        var map = new (NavigationViewItem Item, FontIcon Icon, string Asset)[]
        {
            (NavHome, IconHome, "home.lottie"),
            (NavDownloads, IconDownloads, "download.lottie"),
            (NavHistory, IconHistory, "library-shelf.lottie"),
            (NavTools, IconTools, "toolbox.lottie"),
            (NavAbout, IconAbout, "info.lottie")
        };

        foreach (var (item, icon, asset) in map)
        {
            try
            {
                var options = new AnimatableBitmapOptions
                {
                    Source = new Uri($"ms-appx:///Assets/AnimatedIcons/{asset}"),
                    UseGPU = true,
                    Preload = false
                };

                var bitmap = AnimatableBitmapFactory.Default.Create(options);
                if (bitmap is null)
                    continue;

                // 附加属性：把动画挂到 FontIcon 上，FontIcon 仍是合法的 IconElement
                AnimatableBitmap.SetSource(icon, bitmap);
                AnimatableBitmap.SetAutoStart(icon, false);
                AnimatableBitmap.SetStretch(icon, Stretch.Uniform);

                _lottieBitmaps[icon] = bitmap;

                item.PointerEntered += LottieItem_PointerEntered;
                item.PointerPressed += LottieItem_PointerPressed;
            }
            catch (Exception ex)
            {
                App.LogCrash("[Lottie] " + asset + " 加载失败: " + ex.Message);
            }
        }
    }

    private readonly Dictionary<FontIcon, AnimatableBitmap> _lottieBitmaps = new();

    private void LottieItem_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        PlayLottieAction(sender as NavigationViewItem);
    }

    private void LottieItem_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PlayLottieAction(sender as NavigationViewItem);
    }

    /// <summary>从头播放一次动作段动画。</summary>
    private void PlayLottieAction(NavigationViewItem? item)
    {
        if (item?.Icon is not FontIcon icon)
            return;

        if (!_lottieBitmaps.TryGetValue(icon, out var bitmap))
            return;

        try
        {
            // 复位到开头再播放，避免连续点击时停在上一帧
            AnimatableBitmap.SetAnimationTime(icon, 0);
            bitmap.BeginCommand.Execute(null);
        }
        catch
        {
        }
    }

    private void RootNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_navReady || args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
            return;

        NavigateTo(tag);
    }

    private void NavigateTo(string tag)
    {
        Type? pageType = tag switch
        {
            "Home" => typeof(Views.HomePage),
            "DownloadList" => typeof(Views.DownloadListPage),
            "History" => typeof(Views.HistoryPage),
            "Tools" => typeof(Views.ToolsPage),
            "Settings" => typeof(Views.SettingsPage),
            "About" => typeof(Views.AboutPage),
            _ => null
        };

        if (pageType is not null && ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType);
        }
    }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        if (ContentFrame.Content is not UIElement content)
            return;

        DoubleAnimation animation = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        Storyboard.SetTarget(animation, content);
        Storyboard.SetTargetProperty(animation, "Opacity");

        Storyboard storyboard = new Storyboard();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }
}
