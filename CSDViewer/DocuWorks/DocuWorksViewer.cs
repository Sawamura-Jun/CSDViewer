using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace CSDViewer.DocuWorks;

internal static class DocuWorksViewer
{
    private const string ViewerAppPath = @"Software\Microsoft\Windows\CurrentVersion\App Paths\dwviewer.exe";

    internal static ProcessStartInfo CreateStartInfo(string documentPath)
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
        return startInfo;
    }

    internal static void Start(ProcessStartInfo startInfo)
    {
        using var process = Process.Start(startInfo)
            ?? throw new IOException("DocuWorks Viewerのプロセスを開始できませんでした。");
        StartupDiagnostics.Write("viewer.process_started", $"viewerPid={process.Id}");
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
