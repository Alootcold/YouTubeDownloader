using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace YouTubeDownloader.Services;

/// <summary>
/// 统一的对话框出口。
/// WinUI 同一时刻只允许存在一个 ContentDialog，并发打开会抛 COMException(0x80000019)；
/// 这里用信号量串行化所有弹窗，并吞掉取消/关闭等预期内的异常。
/// </summary>
public class DialogService
{
    private static readonly Lazy<DialogService> _instance = new(() => new DialogService());
    public static DialogService Instance => _instance.Value;

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// 在 UI 线程上串行显示一个对话框。对话框对象由工厂在 UI 线程内创建。
    /// </summary>
    /// <returns>对话框是否成功显示并正常关闭</returns>
    public async Task<bool> ShowAsync(Func<ContentDialog> factory, DispatcherQueue dispatcher)
    {
        if (factory == null || dispatcher == null)
            return false;

        await _gate.WaitAsync();
        try
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            // 注意：不能直接传 async lambda 给 TryEnqueue —— DispatcherQueueHandler 是 void 委托，
            // async lambda 会被编译成 async void，异常逃逸后无人接管。
            // XamlRoot 变化等情况下 ContentDialog.ShowAsync 会抛 TaskCanceledException，
            // 在 async void 里会一路冒到 DispatcherQueue 变成未处理异常。
            // 这里改成同步 lambda 启动一个内部 Task，异常全部由 ShowDialogCoreAsync 收敛。
            var enqueued = dispatcher.TryEnqueue(() => _ = ShowDialogCoreAsync(factory, tcs));

            if (!enqueued)
            {
                tcs.TrySetResult(false);
            }

            return await tcs.Task;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>在 UI 线程上真正创建并显示对话框；所有异常都在此收敛。</summary>
    private async Task ShowDialogCoreAsync(Func<ContentDialog> factory, TaskCompletionSource<bool> tcs)
    {
        try
        {
            var dialog = factory();
            if (dialog == null)
            {
                tcs.TrySetResult(false);
                return;
            }

            // XamlRoot 必须在 UI 线程上、ShowAsync 之前赋值
            var mainWindow = MainWindow.Instance;
            if (mainWindow?.Content != null)
            {
                dialog.XamlRoot = mainWindow.Content.XamlRoot;
            }

            await dialog.ShowAsync();
            tcs.TrySetResult(true);
        }
        catch (TaskCanceledException)
        {
            // XamlRoot 变化 / 宿主卸载导致对话框被取消，属于预期内情况，不当作错误
            tcs.TrySetResult(false);
        }
        catch (Exception ex)
        {
            // 用户取消、窗口关闭、宿主被卸载等情况都不应影响调用方
            App.LogCrash("[Dialog] " + ex.GetType().Name + ": " + ex.Message);
            tcs.TrySetResult(false);
        }
    }

    /// <summary>显示一个仅含文本的提示框。</summary>
    public Task<bool> ShowInfoAsync(string title, string message, string closeText = "确定", DispatcherQueue? dispatcher = null)
    {
        var queue = dispatcher ?? DispatcherQueue.GetForCurrentThread();

        return ShowAsync(() => new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = closeText
        }, queue);
    }
}
