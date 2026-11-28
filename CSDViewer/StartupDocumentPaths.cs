using System.IO;

namespace CSDViewer;

internal static class StartupDocumentPaths
{
    internal static bool IsSupported(string path) => IsSupported(path.AsSpan());

    internal static bool IsSupported(ReadOnlySpan<char> path)
    {
        ReadOnlySpan<char> extension = Path.GetExtension(path);
        return extension.Equals(".xdw", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".xbd", StringComparison.OrdinalIgnoreCase);
    }

    internal static string[] Resolve(IEnumerable<string> arguments, string workingDirectory)
    {
        var paths = new List<string>();
        foreach (string argument in arguments)
        {
            string path = argument.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path))
                continue;

            try
            {
                if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                    && Uri.TryCreate(path, UriKind.Absolute, out Uri? uri) && uri.IsFile)
                    path = uri.LocalPath;

                // 転送先の作業フォルダーに依存しないよう、起動元で絶対パスに解決する。
                path = Path.GetFullPath(path, workingDirectory);
                if (IsSupported(path))
                    paths.Add(path);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // 無効な引数が混ざっていても、残りの文書は開けるようにする。
            }
        }
        return paths.ToArray();
    }
}
