using Microsoft.UI;
using Microsoft.UI.Dispatching;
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
using System.Threading.Tasks;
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

        SetupNavIconAnimations();
    }

    /// <summary>
    /// 侧栏图标动画：点击时压扁再弹性回弹（仿 Microsoft Store），设置齿轮额外转一圈。
    /// 刻意不使用 Storyboard/DoubleAnimation —— 那些 native 动画对象在快速点击时会触发
    /// COM 访问冲突（0xc0000005）。这里改用 DispatcherQueueTimer 逐帧写 RenderTransform 属性，
    /// 纯托管、无 native 动画对象，重复点击也只是重启动画计时，不会崩。
    /// </summary>
    private void SetupNavIconAnimations()
    {
        var items = new (NavigationViewItem Item, bool Spin)[]
        {
            (NavHome, false),
            (NavDownloads, false),
            (NavHistory, false),
            (NavTools, false),
            (NavSettings, true),
            (NavAbout, false)
        };

        foreach (var (item, spin) in items)
        {
            if (item.Icon is not UIElement icon)
                continue;

            icon.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);

            if (spin)
            {
                // 齿轮：旋转，用 RotateTransform
                icon.RenderTransform = new RotateTransform();
                _spinIcons[item] = icon;
            }
            else
            {
                // 其余：压扁回弹，用 ScaleTransform
                icon.RenderTransform = new ScaleTransform();
                _bounceIcons[item] = icon;
            }

            item.Tapped += NavItem_Tapped;
        }
    }

    private readonly Dictionary<NavigationViewItem, UIElement> _bounceIcons = new();
    private readonly Dictionary<NavigationViewItem, UIElement> _spinIcons = new();

    private void NavItem_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not NavigationViewItem item)
            return;

        if (item.Icon is not UIElement icon)
            return;

        if (icon.RenderTransform is ScaleTransform)
            StartBounce(icon);
        else if (icon.RenderTransform is RotateTransform)
            StartSpin(icon);
    }

    // ---- 动画计时器 ----

    private readonly Dictionary<UIElement, DispatcherQueueTimer> _timers = new();

    private const double BounceDurationMs = 620;
    private const double PressDurationMs = 80;
    private const double SpinDurationMs = 700;

    private void StartBounce(UIElement icon)
    {
        if (icon.RenderTransform is not ScaleTransform scale)
            return;

        var timer = GetTimer(icon);
        double elapsed = 0;

        timer.Tick -= OnBounceTick;
        timer.Tick += OnBounceTick;

        void OnBounceTick(object? s, object e)
        {
            elapsed += 16.67;
            if (elapsed >= BounceDurationMs)
            {
                timer.Stop();
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                return;
            }

            if (elapsed <= PressDurationMs)
            {
                // 起势压扁：横向涨、纵向扁
                double p = EaseOutCubic(elapsed / PressDurationMs);
                scale.ScaleX = 1.0 + 0.18 * p;
                scale.ScaleY = 1.0 - 0.18 * p;
            }
            else
            {
                // 弹性回弹
                double p = (elapsed - PressDurationMs) / (BounceDurationMs - PressDurationMs);
                double e2 = EaseOutElastic(p);
                scale.ScaleX = 1.18 + (1.0 - 1.18) * e2;
                scale.ScaleY = 0.82 + (1.0 - 0.82) * e2;
            }
        }

        timer.Start();
    }

    private void StartSpin(UIElement icon)
    {
        if (icon.RenderTransform is not RotateTransform rotate)
            return;

        var timer = GetTimer(icon);
        double elapsed = 0;

        timer.Tick -= OnSpinTick;
        timer.Tick += OnSpinTick;

        void OnSpinTick(object? s, object e)
        {
            elapsed += 16.67;
            if (elapsed >= SpinDurationMs)
            {
                timer.Stop();
                rotate.Angle = 0;
                return;
            }

            double p = elapsed / SpinDurationMs;
            rotate.Angle = 360.0 * EaseOutCubic(p);
        }

        timer.Start();
    }

    private DispatcherQueueTimer GetTimer(UIElement icon)
    {
        if (_timers.TryGetValue(icon, out var existing))
            return existing;

        var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        _timers[icon] = timer;
        return timer;
    }

    private static double EaseOutCubic(double t)
    {
        t = Math.Clamp(t, 0, 1);
        double inv = 1 - t;
        return 1 - inv * inv * inv;
    }

    /// <summary>标准 elastic ease-out（周期 0.75，对应 WinUI ElasticEase Springiness=4）。</summary>
    private static double EaseOutElastic(double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (t <= 0) return 0;
        if (t >= 1) return 1;

        const double period = 0.75;
        double s = period / 4;
        return Math.Pow(2, -10 * t) * Math.Sin((t - s) * (2 * Math.PI) / period) + 1;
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
