using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace CSDViewer.DocuWorks;

internal static class DocuWorksViewer
{
    private const string ViewerAppPath = @"Software\Microsoft\Windows\CurrentVersion\App Paths\dwviewer.exe";

    internal static ProcessStartInfo CreateStartInfo(string documentPath, int? page = null, string? zoomArgument = null)
    {
        if (!File.Exists(documentPath))
            throw new FileNotFoundException("元のファイルが見つからないか、アクセスできません。", documentPath);

        string viewerPath = FindExecutable()
            ?? throw new FileNotFoundException("DocuWorks Viewerが見つかりません。DocuWorksのインストール状態を確認してください。");

        var startInfo = new ProcessStartInfo
        {
            FileName = viewerPath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(viewerPath)!
        };
        // 空白や日本語を含むパスも、1つの引数としてビューアーに渡す。
        startInfo.ArgumentList.Add(documentPath);
        // DocuWorks Viewerの /n とページ番号は空白を挟まず、1つの引数にする。
        if (page is int pageNumber)
            startInfo.ArgumentList.Add("/n" + pageNumber.ToString(CultureInfo.InvariantCulture));
        if (zoomArgument is not null)
            startInfo.ArgumentList.Add(zoomArgument);

        return startInfo;
    }

    internal static string GetZoomArgument(bool isFit, double scale)
    {
        if (isFit)
            return "/mp";

        // 両ビューアーの100%での描画寸法を換算し、指定可能な整数の倍率に丸める。
        double percent = 100 * scale * ViewerSettings.ReferenceDpi / ViewerSettings.DocuWorksViewerReferenceDpi;
        int zoom = (int)Math.Clamp(Math.Round(percent), ViewerSettings.DocuWorksViewerMinimumZoom,
            ViewerSettings.DocuWorksViewerMaximumZoom);
        return "/m" + zoom.ToString(CultureInfo.InvariantCulture);
    }

    internal static Process Start(ProcessStartInfo startInfo)
    {
        var process = Process.Start(startInfo)
            ?? throw new IOException("DocuWorks Viewerのプロセスを開始できませんでした。");
        StartupDiagnostics.Write("viewer.process_started", $"viewerPid={process.Id}");
        return process;
    }

    internal static async Task ApplyPlacementAsync(Process process, string path, WindowScreen.WindowPlacement placement)
    {
        string fileName = Path.GetFileName(path);
        long started = Stopwatch.GetTimestamp();
        try
        {
            do
            {
                // Refreshで起動途中にキャッシュされたウィンドウハンドルを更新する。
                process.Refresh();
                if (process.HasExited)
                    return;

                nint handle = process.MainWindowHandle;
                if (handle != 0 && process.WaitForInputIdle(0))
                {
                    string title = process.MainWindowTitle;
                    if (title.StartsWith(fileName, StringComparison.OrdinalIgnoreCase)
                        || title.StartsWith(path, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!WindowScreen.ApplyPlacement(handle, placement))
                            StartupDiagnostics.Write("viewer.placement.skipped", "reason=set-window-placement");
                        return;
                    }
                }

                await Task.Delay(ViewerSettings.DocuWorksViewerWindowPollMilliseconds).ConfigureAwait(false);
            } while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < ViewerSettings.DocuWorksViewerWindowTimeoutMilliseconds);

            StartupDiagnostics.Write("viewer.placement.skipped", "reason=window-timeout");
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            // 起動直後にビューアーが終了した場合も、文書を開く処理自体は成功として扱う。
            StartupDiagnostics.Write("viewer.placement.skipped", StartupDiagnostics.ErrorDetails(error));
        }
    }

    private static string? FindExecutable()
    {
        try
        {
            string? path = DocuWorksDocument.GetViewerPath();
            if (IsExecutablePath(path))
                return path;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // SDKから取得できない場合は、Windowsに登録されたビューアーを探す。
        }

        // 32ビット版と64ビット版のアプリ登録を両方調べる。
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var app = root.OpenSubKey(ViewerAppPath);
                string? path = (app?.GetValue(null) as string)?.Trim('"');
                if (IsExecutablePath(path))
                    return path;
            }
        }

        return null;
    }

    private static bool IsExecutablePath(string? path) =>
        path is not null && Path.IsPathFullyQualified(path) && File.Exists(path);
}
