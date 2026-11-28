using System.IO;
using System.Security;
using Microsoft.Win32;

namespace CSDViewer;

/// <summary>WPFの初期化前に使用する起動設定。</summary>
internal static class StartupSettings
{
    internal const int RequestTimeoutMilliseconds = 5000;
    internal const int RequestPathLimit = 256;
    internal const int RequestByteLimit = 1024 * 1024;
    internal const string DiagnosticLogDirectoryName = "Logs";
    internal const int DiagnosticLogFlushTimeoutMilliseconds = 1000;

    private const string UserSettingsKey = @"Software\CSDViewer";
    private const string OpenInDocuWorksWithControlValue = "OpenInDocuWorksWithControl";
    private const bool DefaultOpenInDocuWorksWithControl = true;

    // 通知領域で保存した値を、次に起動したプロセスからユーザー単位で読み取る。
    internal static bool OpenInDocuWorksWithControl
    {
        get
        {
            try
            {
                using var settings = Registry.CurrentUser.OpenSubKey(UserSettingsKey);
                if (settings?.GetValue(OpenInDocuWorksWithControlValue) is int value)
                    return value != 0;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
            {
                // ユーザー設定を読み取れない場合も既定の動作で起動する。
            }

            return DefaultOpenInDocuWorksWithControl;
        }
    }

    internal static bool TrySetOpenInDocuWorksWithControl(bool enabled)
    {
        try
        {
            using var settings = Registry.CurrentUser.CreateSubKey(UserSettingsKey);
            settings.SetValue(OpenInDocuWorksWithControlValue, enabled ? 1 : 0, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }
}
