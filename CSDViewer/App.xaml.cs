using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace CSDViewer;

public partial class App : Application
{
    private const int KeyDownMessage = 0x0100;
    private const int SystemKeyDownMessage = 0x0104;
    private const long PreviousKeyDownFlag = 1L << 30;

    private readonly SingleInstanceBroker? instanceBroker;
    private readonly StartupRequestBuffer? startupRequests;
    private readonly string[] startupPaths = [];
    private readonly Queue<string[]> openRequests = new();
    private TrayIcon? trayIcon;
    private bool processingOpenRequests;
    private bool exiting;
    private bool highQualityDownsampling = ViewerSettings.DefaultHighQualityDownsampling;
    private bool useThumbnailsDuringPageTurn = ViewerSettings.DefaultUseThumbnailsDuringPageTurn;
    private int nextStartupWindowIndex;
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
#if CSDVIEWER_STARTUP_DIAGNOSTICS
        ComponentDispatcher.ThreadFilterMessage += LogShortcutMessage;
#endif
        StartupDiagnostics.Write("app.startup", $"documents={startupPaths.Length} {StartupDiagnostics.ForegroundWindow()}");

        trayIcon = new TrayIcon(() => QueueOpenRequest([], "tray"), ToggleDownsamplingQuality, TogglePageTurnThumbnails,
            () => Dispatcher.InvokeAsync(ExitApplication));

        // 初回の起動引数を先に処理し、WPFの初期化中に届いた要求はその後に表示する。
        EnqueueOpenRequest(startupPaths, "startup");
        startupRequests?.Attach(paths => QueueOpenRequest(paths, "forwarded"));
    }

    private static void LogShortcutMessage(ref MSG message, ref bool handled)
    {
        // WPFに変換される前に、DocuWorks Viewerを開くキーの押下を記録する。
        if (GetShortcutRepeat(message, ViewerSettings.OpenInDocuWorksShortcutKey) is bool repeat)
            StartupDiagnostics.Write("key.e.native", $"window=0x{message.hwnd.ToInt64():X} system={message.message == SystemKeyDownMessage} repeat={repeat} handled={handled} {StartupDiagnostics.ForegroundWindow()}");
    }

    internal static bool? GetShortcutRepeat(MSG message, Key key) =>
        message.message is KeyDownMessage or SystemKeyDownMessage && message.wParam == KeyInterop.VirtualKeyFromKey(key)
            ? (message.lParam.ToInt64() & PreviousKeyDownFlag) != 0
            : null;

    private void QueueOpenRequest(string[] paths, string source)
    {
        // パイプの受信スレッドから、ウィンドウを操作できるUIスレッドへ切り替える。
        StartupDiagnostics.Write("app.request.post", $"source={source} documents={paths.Length}");
        Dispatcher.InvokeAsync(() => EnqueueOpenRequest(paths, source));
    }

    private void EnqueueOpenRequest(string[] paths, string source)
    {
        if (exiting)
            return;
        StartupDiagnostics.Write("app.request.dispatch", $"source={source} documents={paths.Length} pending={openRequests.Count} {StartupDiagnostics.ForegroundWindow()}");

        openRequests.Enqueue(paths);
        if (processingOpenRequests)
            return;

        processingOpenRequests = true;
        try
        {
            // ウィンドウの表示中に別の要求が届いても、到着順に処理する。
            while (!exiting && openRequests.TryDequeue(out string[]? request))
                OpenWindows(request);
        }
        finally
        {
            processingOpenRequests = false;
        }
    }

    private void OpenWindows(string[] paths)
    {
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

                bool activated = existing.Activate();
                existing.LogInputState("window.activate", $"existing=True result={activated}");
            }
            return;
        }

        foreach (string path in paths)
        {
            if (exiting)
                return;
            OpenWindow(path);
        }
    }

    internal void OpenWindow(string? path = null, MainWindow? near = null)
    {
        var window = new MainWindow();
        window.SetDownsamplingQuality(highQualityDownsampling);
        window.SetPageTurnThumbnails(useThumbnailsDuringPageTurn);
        window.Closed += ViewerWindow_Closed;
        MainWindow ??= window;

        // 起動要求が分かれて届いても順番にずらし、すべて閉じた後は中央から再開する。
        if (!Windows.OfType<MainWindow>().Any(other => other != window && other.IsVisible))
            nextStartupWindowIndex = 0;

        int startupIndex = near is null ? nextStartupWindowIndex++ : 0;
        if (path is null)
            window.PrepareEmptyStartup(near);
        else if (startupIndex > 0)
            window.CascadeStartupPosition(startupIndex);

        // 常駐側が前面化できる間に表示し、寸法取得中もキー入力を受け付ける。
        StartupDiagnostics.Write("window.show.begin", $"hasStartupDocument={path is not null} {StartupDiagnostics.ForegroundWindow()}");
        window.Show();
        window.LogInputState("window.show.end");
        bool activated = window.Activate();
        window.LogInputState("window.activate", $"existing=False result={activated}");

        if (path is not null)
            _ = window.OpenDocumentAsync(path, startupIndex);
    }

    private bool ToggleDownsamplingQuality()
    {
        highQualityDownsampling = !highQualityDownsampling;
        foreach (var window in Windows.OfType<MainWindow>())
            window.SetDownsamplingQuality(highQualityDownsampling);

        return highQualityDownsampling;
    }

    private bool TogglePageTurnThumbnails()
    {
        useThumbnailsDuringPageTurn = !useThumbnailsDuringPageTurn;
        foreach (var window in Windows.OfType<MainWindow>())
            window.SetPageTurnThumbnails(useThumbnailsDuringPageTurn);

        return useThumbnailsDuringPageTurn;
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
#if CSDVIEWER_STARTUP_DIAGNOSTICS
        ComponentDispatcher.ThreadFilterMessage -= LogShortcutMessage;
#endif
        trayIcon?.Dispose();
        instanceBroker?.Dispose();
        base.OnExit(e);
    }
}
