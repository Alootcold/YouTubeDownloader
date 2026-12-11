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
    /// 侧栏图标动画：按下瞬间压扁并倾斜，再用弹性回弹；齿轮则原地转一圈。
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

            // 缩放与旋转必须组合：RenderTransform 只能挂一个 Transform
            var group = new TransformGroup();
            var scale = new ScaleTransform();
            var rotate = new RotateTransform();
            var translate = new TranslateTransform();
            group.Children.Add(scale);
            group.Children.Add(rotate);
            group.Children.Add(translate);
            icon.RenderTransform = group;

            var anim = new IconAnim(scale, rotate, translate, spin);
            _iconAnims[icon] = anim;

            // 按下即动（视觉反馈最快），松手不重复触发
            icon.PointerPressed += Icon_PointerPressed;
            item.Tapped += NavItem_Tapped;
        }
    }

    private sealed class IconAnim
    {
        public ScaleTransform Scale { get; }
        public RotateTransform Rotate { get; }
        public TranslateTransform Translate { get; }
        public bool IsSpin { get; }

        public IconAnim(ScaleTransform scale, RotateTransform rotate, TranslateTransform translate, bool isSpin)
        {
            Scale = scale;
            Rotate = rotate;
            Translate = translate;
            IsSpin = isSpin;
        }
    }

    private readonly Dictionary<UIElement, IconAnim> _iconAnims = new();
    private readonly Dictionary<UIElement, DispatcherQueueTimer> _timers = new();
    private readonly Dictionary<UIElement, long> _lastAnimStart = new();

    private void Icon_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement icon)
            StartAnim(icon);
    }

    private void NavItem_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is NavigationViewItem item && item.Icon is UIElement icon)
            StartAnim(icon);
    }

    // ---- 动画参数 ----

    private const double PressDurationMs = 110;
    private const double BounceDurationMs = 720;
    private const double SpinDurationMs = 820;

    // 峰值：横向撑大、纵向压扁，并伴随倾斜
    private const double PeakScaleX = 1.45;
    private const double PeakScaleY = 0.62;
    private const double PeakAngle = -12.0;
    private const double PeakShiftY = -6.0;

    private void StartAnim(UIElement icon)
    {
        if (!_iconAnims.TryGetValue(icon, out var anim))
            return;

        // 按下与松手会连续触发，150ms 内只启动一次
        long now = Environment.TickCount64;
        if (_lastAnimStart.TryGetValue(icon, out long last) && now - last < 150)
            return;
        _lastAnimStart[icon] = now;

        if (anim.IsSpin)
            StartSpin(icon, anim);
        else
            StartBounce(icon, anim);
    }

    private void StartBounce(UIElement icon, IconAnim anim)
    {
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
                anim.Scale.ScaleX = 1.0;
                anim.Scale.ScaleY = 1.0;
                anim.Rotate.Angle = 0;
                anim.Translate.Y = 0;
                return;
            }

            if (elapsed <= PressDurationMs)
            {
                // 起势：横向撑大、纵向压扁、轻微倾斜
                double p = EaseOutCubic(elapsed / PressDurationMs);
                anim.Scale.ScaleX = 1.0 + (PeakScaleX - 1.0) * p;
                anim.Scale.ScaleY = 1.0 + (PeakScaleY - 1.0) * p;
                anim.Rotate.Angle = PeakAngle * p;
                anim.Translate.Y = PeakShiftY * p;
            }
            else
            {
                // 弹性回弹
                double p = (elapsed - PressDurationMs) / (BounceDurationMs - PressDurationMs);
                double e2 = EaseOutElastic(p);
                anim.Scale.ScaleX = PeakScaleX + (1.0 - PeakScaleX) * e2;
                anim.Scale.ScaleY = PeakScaleY + (1.0 - PeakScaleY) * e2;
                anim.Rotate.Angle = PeakAngle * (1.0 - e2);
                anim.Translate.Y = PeakShiftY * (1.0 - e2);
            }
        }

        timer.Start();
    }

    private void StartSpin(UIElement icon, IconAnim anim)
    {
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
                anim.Rotate.Angle = 0;
                anim.Scale.ScaleX = 1.0;
                anim.Scale.ScaleY = 1.0;
                anim.Translate.Y = 0;
                return;
            }

            double p = elapsed / SpinDurationMs;

            // 转一圈（先快后慢）
            anim.Rotate.Angle = 360.0 * EaseOutCubic(p);

            // 同步做一个缩放脉冲，让转动更醒目
            double pulse = Math.Sin(p * Math.PI);
            anim.Scale.ScaleX = 1.0 + 0.38 * pulse;
            anim.Scale.ScaleY = 1.0 + 0.38 * pulse;
            anim.Translate.Y = -5.0 * pulse;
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
