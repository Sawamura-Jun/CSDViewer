using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading.Channels;

namespace CSDViewer;

internal static class StartupDiagnostics
{
    internal const string BuildSymbol = "CSDVIEWER_STARTUP_DIAGNOSTICS";

    private static readonly Channel<string> entries = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
    {
        SingleReader = true
    });
    private static readonly Task writer = Task.Run(WriteLogAsync);

    [Conditional(BuildSymbol)]
    internal static void Write(string eventName, string details = "") =>
        entries.Writer.TryWrite($"{DateTimeOffset.Now:O} pid={Environment.ProcessId} thread={Environment.CurrentManagedThreadId} {eventName} {details}");

    [Conditional(BuildSymbol)]
    internal static void Complete()
    {
        entries.Writer.TryComplete();
        // 転送だけで終了するプロセスも、ログの書き込みを短時間だけ待つ。
        _ = writer.Wait(StartupSettings.DiagnosticLogFlushTimeoutMilliseconds);
    }

    internal static string ForegroundWindow()
    {
        nint handle = GetForegroundWindow();
        uint processId = 0;
        if (handle != 0)
            _ = GetWindowThreadProcessId(handle, out processId);
        return $"foregroundWindow=0x{handle.ToInt64():X} foregroundPid={processId}";
    }

    internal static string ErrorDetails(Exception error) => $"error={error.GetType().Name} hresult=0x{error.HResult:X8}";

    private static async Task WriteLogAsync()
    {
        try
        {
            string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (localData.Length == 0)
                return;

            // 常駐と追加起動のログをプロセスごとに分け、同時に書き込めるようにする。
            string directory = Path.Combine(localData, ViewerSettings.ApplicationName, StartupSettings.DiagnosticLogDirectoryName);
            Directory.CreateDirectory(directory);
            string logPath = Path.Combine(directory, $"startup-{DateTime.UtcNow:yyyyMMdd-HHmmss.fffffff}-{Environment.ProcessId}.log");
            using var stream = new FileStream(logPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var output = new StreamWriter(stream) { AutoFlush = true };
            await foreach (string entry in entries.Reader.ReadAllAsync().ConfigureAwait(false))
                await output.WriteLineAsync(entry).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            // 保存先を利用できなくても通常の起動と操作を続ける。
            Debug.WriteLine($"起動ログを保存できませんでした。{ErrorDetails(error)}");
        }
        finally
        {
            entries.Writer.TryComplete();
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
