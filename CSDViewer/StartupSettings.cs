namespace CSDViewer;

/// <summary>WPFの初期化前に使用する通信設定。</summary>
internal static class StartupSettings
{
    internal const int RequestTimeoutMilliseconds = 5000;
    internal const int RequestPathLimit = 256;
    internal const int RequestByteLimit = 1024 * 1024;
}
