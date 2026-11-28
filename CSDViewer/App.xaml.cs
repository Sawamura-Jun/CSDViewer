using System.Windows;

namespace CSDViewer;

public partial class App : Application
{
    private readonly SingleInstanceBroker? instanceBroker;
    private readonly StartupRequestBuffer? startupRequests;
    private readonly string[] startupPaths = [];
    private readonly Queue<string[]> openRequests = new();
    private TrayIcon? trayIcon;
    private bool processingOpenRequests;
    private bool exiting;
    internal bool LastClosedFitWheelZoomEnabled { get; private set; }

    public App()
    {
    }

    internal App(SingleInstanceBroker broker, StartupRequestBuffer requests, string[] paths)
    {
        instanceBroker = broker;
        startupRequests = requests;
        startupPaths = paths;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        trayIcon = new TrayIcon(() => QueueOpenRequest([]), () => Dispatcher.InvokeAsync(ExitApplication));

        // 初回の起動引数を先に処理し、WPFの初期化中に届いた要求はその後に表示する。
        EnqueueOpenRequest(startupPaths);
        startupRequests?.Attach(QueueOpenRequest);
    }

    private void QueueOpenRequest(string[] paths)
    {
        // パイプの受信スレッドから、ウィンドウを操作できるUIスレッドへ切り替える。
        Dispatcher.InvokeAsync(() => EnqueueOpenRequest(paths));
    }

    private async void EnqueueOpenRequest(string[] paths)
    {
        if (exiting)
            return;

        openRequests.Enqueue(paths);
        if (processingOpenRequests)
            return;

        processingOpenRequests = true;
        try
        {
            // 先頭ページの寸法取得中も、後続の起動要求は到着順に処理する。
            while (!exiting && openRequests.TryDequeue(out string[]? request))
                await OpenWindowsAsync(request);
        }
        finally
        {
            processingOpenRequests = false;
        }
    }

    private async Task OpenWindowsAsync(string[] paths)
    {
        if (paths.Length == 0)
        {
            var windows = Windows.OfType<MainWindow>().Where(window => window.IsVisible).ToArray();
            var existing = windows.FirstOrDefault(window => window.IsActive) ?? windows.LastOrDefault();
            if (existing is null)
                await OpenWindowAsync();
            else
            {
                if (existing.WindowState == WindowState.Minimized)
                    existing.WindowState = WindowState.Normal;

                existing.Activate();
            }
            return;
        }

        foreach (string path in paths)
        {
            if (exiting)
                return;
            await OpenWindowAsync(path);
        }
    }

    private async Task OpenWindowAsync(string? path = null)
    {
        var window = new MainWindow();
        window.Closed += ViewerWindow_Closed;
        MainWindow ??= window;

        if (path is null)
            window.PrepareEmptyStartup();
        else
            await window.PrepareStartupDocumentAsync(path);

        if (exiting)
            return;

        window.Show();
        window.Activate();

        if (path is not null)
            _ = window.OpenDocumentAsync(path);
    }

    private void ViewerWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is MainWindow window)
            LastClosedFitWheelZoomEnabled = window.IsFitWheelZoomEnabled;

        var remaining = Windows.OfType<MainWindow>().FirstOrDefault(window => !ReferenceEquals(window, sender));
        // 常駐中に閉じたウィンドウやその画像が保持されないようにする。
        if (ReferenceEquals(MainWindow, sender))
            MainWindow = remaining;

        if (exiting && remaining is null)
            Shutdown();
    }

    private void ExitApplication()
    {
        if (exiting)
            return;

        exiting = true;
        openRequests.Clear();
        instanceBroker?.Dispose();
        var windows = Windows.OfType<MainWindow>().ToArray();
        if (windows.Length == 0)
            Shutdown();

        // 読み込み中の画面は描画が終わってから閉じ、最後の画面でアプリを終了する。
        foreach (var window in windows)
            window.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        exiting = true;
        trayIcon?.Dispose();
        instanceBroker?.Dispose();
        base.OnExit(e);
    }
}
