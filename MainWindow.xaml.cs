using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WinRT.Interop;
using YouTubeDownloader.Services;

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

        // 首页已就绪后再检查引擎更新：
        // 此时首页的 ViewModel 已订阅状态变化，"正在检测…"提示才能显示出来。
        _ = CheckEngineUpdateAsync();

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
        // 齿轮（NavSettings）用 WinUI 内置 AnimatedSettingsVisualSource，自带动画，无需自绘
        var items = new[] { NavHome, NavDownloads, NavHistory, NavTools, NavAbout };

        foreach (var item in items)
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

            var anim = new IconAnim(scale, rotate, translate, CreateTimer(icon));
            _iconAnims[icon] = anim;

            // 按下即动（视觉反馈最快），松手不重复触发
            icon.PointerPressed += Icon_PointerPressed;
            item.Tapped += NavItem_Tapped;
        }
    }

    /// <summary>
    /// 单个图标的动画状态。Elapsed 与 Timer 都由状态对象自己持有，
    /// 避免每次点击都新建委托导致 Tick handler 无限累积。
    /// </summary>
    private sealed class IconAnim
    {
        public ScaleTransform Scale { get; }
        public RotateTransform Rotate { get; }
        public TranslateTransform Translate { get; }
        public long StartTicks { get; set; }
        public DispatcherQueueTimer Timer { get; }

        public IconAnim(ScaleTransform scale, RotateTransform rotate, TranslateTransform translate,
                        DispatcherQueueTimer timer)
        {
            Scale = scale;
            Rotate = rotate;
            Translate = translate;
            Timer = timer;
        }
    }

    private readonly Dictionary<UIElement, IconAnim> _iconAnims = new();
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
    // 峰值：横向撑大、纵向压扁，并伴随倾斜与上跳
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

        // 复位并重新计时；同一个图标复用同一个 Timer，不会重复挂 handler
        anim.StartTicks = Environment.TickCount64;
        anim.Timer.Stop();
        anim.Timer.Start();
    }

    /// <summary>所有图标共用这一个 Tick 处理函数，handler 只挂一次。</summary>
    private void OnAnimTick(UIElement icon)
    {
        if (!_iconAnims.TryGetValue(icon, out var anim))
            return;

        // 用真实时间计算进度，避免 timer 间隔漂移导致动画时长不准
        double elapsed = Environment.TickCount64 - anim.StartTicks;

        if (elapsed >= BounceDurationMs)
        {
            anim.Timer.Stop();
            anim.Scale.ScaleX = 1.0;
            anim.Scale.ScaleY = 1.0;
            anim.Rotate.Angle = 0;
            anim.Translate.Y = 0;
            return;
        }

        if (elapsed <= PressDurationMs)
        {
            // 起势：横向撑大、纵向压扁、轻微倾斜、上跳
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

    private DispatcherQueueTimer CreateTimer(UIElement icon)
    {
        var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        // handler 只在创建时挂一次，内部按 icon 取状态
        timer.Tick += (s, e) => OnAnimTick(icon);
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

    /// <summary>检查引擎更新，结果会同步到设置页与首页提示条。</summary>
    private static async Task CheckEngineUpdateAsync()
    {
        try
        {
            // 每次启动都真正检查一次，不受节流限制
            EngineUpdateService.Instance.ForceNextCheck();
            await EngineUpdateService.Instance.CheckYtDlpAsync();
        }
        catch (Exception ex)
        {
            App.LogCrash("[UpdateCheck] " + ex.Message);
        }
    }

    /// <summary>切换到设置页（首页的更新提示用）。</summary>
    public void NavigateToSettings()
    {
        if (!_navReady)
            return;

        RootNav.SelectedItem = NavSettings;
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

        FadeIn(content);
    }

    /// <summary>页面淡入的计时器：保留强引用，避免动画中途被 GC 回收。</summary>
    private DispatcherQueueTimer? _pageFadeTimer;

    /// <summary>
    /// 页面切换淡入：180ms，cubic-bezier(0.2, 0, 0, 1) 的视觉等价（ease-out cubic）。
    ///
    /// 刻意不使用 Storyboard/DoubleAnimation —— 那类 native 动画对象一旦失去强引用被
    /// GC 回收，底层动画管理器仍持有它就会在 Microsoft.UI.Xaml.dll 内触发访问冲突
    /// （0xc0000005）。侧栏图标动画早就因此换成了 DispatcherQueueTimer，这里保持一致：
    /// 纯托管、无 native 动画对象。
    /// </summary>
    private void FadeIn(UIElement content)
    {
        const int durationMs = 180;

        var queue = DispatcherQueue.GetForCurrentThread();
        if (queue == null)
        {
            content.Opacity = 1;
            return;
        }

        // 上一次淡入还没结束就又导航了：先停掉，避免两个计时器同时写 Opacity
        _pageFadeTimer?.Stop();

        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        _pageFadeTimer = timer;

        long start = Environment.TickCount64;
        content.Opacity = 0;

        void OnTick(object? sender, object args)
        {
            double elapsed = Environment.TickCount64 - start;
            double p = Math.Clamp(elapsed / (double)durationMs, 0, 1);

            content.Opacity = 1 - Math.Pow(1 - p, 3);

            if (p >= 1)
            {
                timer.Stop();
                timer.Tick -= OnTick;
                content.Opacity = 1;

                if (ReferenceEquals(_pageFadeTimer, timer))
                {
                    _pageFadeTimer = null;
                }
            }
        }

        timer.Tick += OnTick;
        timer.Start();
    }
}
