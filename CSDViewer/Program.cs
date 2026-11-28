using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;

namespace CSDViewer;

internal static class Program
{
    // WPFのUIを起動する場合も、このメインスレッドをSTAのまま使う。
    [STAThread]
    public static int Main(string[] args)
    {
        string[] paths = StartupDocumentPaths.Resolve(args, Environment.CurrentDirectory);
        string pipeName = SingleInstanceBroker.ApplicationPipeName;
        var requests = new StartupRequestBuffer();
        SingleInstanceBroker? broker = SingleInstanceBroker.TryStart(pipeName, requests.Enqueue);
        if (broker is null)
        {
            try
            {
                SingleInstanceBroker.ForwardAsync(pipeName, paths).GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException or ArgumentException)
            {
                // 転送中に常駐先が終了した場合は、この起動が受信役を引き継ぐ。
                broker = SingleInstanceBroker.TryStart(pipeName, requests.Enqueue);
                if (broker is null)
                    return ShowForwardingError();
            }
        }

        using (broker)
            return RunApplication(broker, requests, paths);
    }

    // インライン化を防ぎ、転送だけで終了する起動ではWPFを初期化しない。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApplication(SingleInstanceBroker broker, StartupRequestBuffer requests, string[] paths)
    {
        // ウィンドウを閉じた後、常駐プロセスが起動元のフォルダーをロックしないようにする。
        Environment.CurrentDirectory = Environment.SystemDirectory;
        var app = new App(broker, requests, paths);
        app.InitializeComponent();
        return app.Run();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ShowForwardingError()
    {
        MessageBox.Show("常駐中のCSDViewerに起動要求を送れませんでした。もう一度開いてください。",
            ViewerSettings.ApplicationName, MessageBoxButton.OK, MessageBoxImage.Error);
        return 1;
    }
}
