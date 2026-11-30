using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using CSDViewer.DocuWorks;

namespace CSDViewer;

internal static class Program
{
    private const int VirtualKeyControl = 0x11;

    // WPFのUIを起動する場合も、このメインスレッドをSTAのまま使う。
    [STAThread]
    public static int Main(string[] args)
    {
        // 最上位ビット（符号ビット）で、起動時点で左右いずれかのCtrlが押されているかを判定する。
        bool controlPressed = GetAsyncKeyState(VirtualKeyControl) < 0;
        return RunStartupWithDiagnostics(args, controlPressed);
    }

    // ログと起動処理の初期化より前に、MainでCtrlの状態を取得する。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunStartupWithDiagnostics(string[] args, bool controlPressed)
    {
        try
        {
            StartupDiagnostics.Write("process.start", $"build={typeof(Program).Module.ModuleVersionId} control={controlPressed} arguments={args.Length} {StartupDiagnostics.ForegroundWindow()}");
            int exitCode = RunStartup(args, controlPressed);
            StartupDiagnostics.Write("process.exit", $"exitCode={exitCode}");
            return exitCode;
        }
        finally
        {
            StartupDiagnostics.Complete();
        }
    }

    private static int RunStartup(string[] args, bool controlPressed)
    {
        string[] paths = StartupDocumentPaths.Resolve(args, Environment.CurrentDirectory);
        if (paths.Length > 0 && ShouldOpenInDocuWorks(controlPressed, StartupSettings.OpenInDocuWorksWithControl))
        {
            StartupDiagnostics.Write("startup.route", $"target=docuworks documents={paths.Length}");
            return OpenStartupDocumentsInDocuWorks(paths);
        }

        string pipeName = SingleInstanceBroker.ApplicationPipeName;
        var requests = new StartupRequestBuffer();
        SingleInstanceBroker? broker = SingleInstanceBroker.TryStart(pipeName, requests.Enqueue);
        if (broker is null)
        {
            StartupDiagnostics.Write("startup.route", $"target=resident documents={paths.Length}");
            try
            {
                SingleInstanceBroker.ForwardAsync(pipeName, paths).GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException or ArgumentException)
            {
                StartupDiagnostics.Write("startup.forward.failed", StartupDiagnostics.ErrorDetails(error));
                // 転送中に常駐先が終了した場合は、この起動が受信役を引き継ぐ。
                broker = SingleInstanceBroker.TryStart(pipeName, requests.Enqueue);
                if (broker is null)
                    return ShowStartupError("常駐中のCSDViewerに起動要求を送れませんでした。もう一度開いてください。");
            }
        }

        StartupDiagnostics.Write("startup.route", $"target=new-resident documents={paths.Length}");
        using (broker)
            return RunApplication(broker, requests, paths);
    }

    // 設定がオフの場合は、Ctrlを押していないときにDocuWorks Viewerを開く。
    internal static bool ShouldOpenInDocuWorks(bool controlPressed, bool openInDocuWorksWithControl) =>
        controlPressed == openInDocuWorksWithControl;

    private static int OpenStartupDocumentsInDocuWorks(string[] paths)
    {
        var failures = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                using var process = DocuWorksViewer.Start(DocuWorksViewer.CreateStartInfo(path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or SecurityException)
            {
                StartupDiagnostics.Write("viewer.launch.failed", StartupDiagnostics.ErrorDetails(error));
                // 1件開けなくても、残りの文書は標準ビューアーに渡す。
                failures.Add($"{Path.GetFileName(path)}  {error.Message}");
            }
        }

        if (failures.Count == 0)
            return 0;

        return ShowStartupError($"DocuWorks Viewerで開けませんでした。\n\n{string.Join(Environment.NewLine, failures)}");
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
    private static int ShowStartupError(string message)
    {
        MessageBox.Show(message, ViewerSettings.ApplicationName, MessageBoxButton.OK, MessageBoxImage.Error);
        return 1;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int virtualKey);
}
