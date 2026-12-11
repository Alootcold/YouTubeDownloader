using Microsoft.UI.Xaml;
using System;
using System.Threading.Tasks;
using YouTubeDownloader.Services;

namespace YouTubeDownloader;

public partial class App : Application
{
    public static DownloadEngineService EngineService { get; private set; } = null!;

    public App()
    {
        this.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        LogCrash("=== App 启动 ===");

        // 主题只能在启动时设置，运行期修改会抛 NotSupportedException。
        this.RequestedTheme = ApplicationTheme.Dark;

        EngineService = DownloadEngineService.Instance;

        this.InitializeComponent();
        LogCrash("=== App 初始化完成 ===");
    }

    internal static void LogCrash(string message)
    {
        try
        {
            string path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "videokeep_crash.log");
            System.IO.File.AppendAllText(path, DateTime.Now + " " + message + Environment.NewLine);
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var window = new MainWindow();
            window.Activate();
        }
        catch (Exception ex)
        {
            LogCrash("[OnLaunched] " + ex);
            throw;
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        if (e.Exception is OperationCanceledException)
        {
            // 取消操作引发的异常属于正常流程，静默处理
            e.Handled = true;
            return;
        }

        LogCrash("[Unhandled] " + e.Exception);
        e.Handled = true;
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        // 取消操作会产生已取消的 Task，若无人 await 就会走到这里
        var inner = e.Exception?.InnerException ?? e.Exception;
        if (inner is OperationCanceledException)
        {
            e.SetObserved();
            return;
        }

        LogCrash("[UnobservedTask] " + e.Exception);
        e.SetObserved();
    }
}
