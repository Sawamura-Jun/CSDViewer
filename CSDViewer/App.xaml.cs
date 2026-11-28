using System.Windows;

namespace CSDViewer;

public partial class App : Application
{
    private readonly SingleInstanceBroker? instanceBroker;
    private readonly StartupRequestBuffer? startupRequests;
    private readonly string[] startupPaths = [];
    private TrayIcon? trayIcon;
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
        OpenWindows(startupPaths);
        startupRequests?.Attach(QueueOpenRequest);
    }

    private void QueueOpenRequest(string[] paths)
    {
        // パイプの受信スレッドから、ウィンドウを操作できるUIスレッドへ切り替える。
        Dispatcher.InvokeAsync(() => OpenWindows(paths));
    }

    private void OpenWindows(string[] paths)
    {
        if (exiting)
            return;

        if (paths.Length == 0)
        {
            var windows = Windows.OfType<MainWindow>().Where(window => window.IsVisible).ToArray();
            var existing = windows.FirstOrDefault(window => window.IsActive) ?? windows.LastOrDefault();
            if (existing is null)
                OpenWindow();
            else
            {
                if (existing.WindowState == WindowState.Minimized)
                    existing.WindowState = WindowState.Normal;

                existing.Activate();
            }
            return;
        }

        foreach (string path in paths)
            OpenWindow(path);
    }

    private void OpenWindow(string? path = null)
    {
        var window = new MainWindow();
        window.Closed += ViewerWindow_Closed;
        MainWindow ??= window;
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
