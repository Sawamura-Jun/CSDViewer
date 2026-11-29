using System.IO;

namespace CSDViewer;

internal static class DesktopFileSave
{
    internal static string DefaultDirectory
    {
        get
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string? oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            // Windowsの既知フォルダーを優先し、OneDriveへ移動したデスクトップにも対応する。
            string[] candidates = [
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                string.IsNullOrWhiteSpace(oneDrive) ? "" : Path.Combine(oneDrive, "Desktop"),
                Path.Combine(profile, "Desktop"), profile];
            return candidates.FirstOrDefault(Directory.Exists)
                ?? throw new DirectoryNotFoundException("デスクトップフォルダーが見つかりませんでした。");
        }
    }

    internal static Task<string> CopyAsync(string source, string target, bool overwrite, CancellationToken token = default) =>
        Task.Run(async () =>
        {
            token.ThrowIfCancellationRequested();
            source = Path.GetFullPath(source);
            target = Path.GetFullPath(target);
            if (!File.Exists(source))
                throw new FileNotFoundException("元の文書ファイルが見つかりませんでした。", source);
            if (source.Equals(target, StringComparison.OrdinalIgnoreCase))
                return target;
            if (Directory.Exists(target))
                throw new IOException("保存先に同じ名前のフォルダーがあります。");

            const int bufferSize = ViewerSettings.DesktopSaveBufferSize;
            const FileOptions options = FileOptions.Asynchronous | FileOptions.SequentialScan;
            DateTime modified = File.GetLastWriteTimeUtc(source);
            DateTime accessed = File.GetLastAccessTimeUtc(source);
            string temporary = Path.Combine(Path.GetDirectoryName(target)!, $".CSDViewer-save-{Guid.NewGuid():N}.tmp");

            // コピーが完了してから保存先の名前に変更し、失敗や中止で既存ファイルを壊さない。
            try
            {
                await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, options))
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize, options))
                {
                    await input.CopyToAsync(output, bufferSize, token);
                    await output.FlushAsync(token);
                }

                File.SetLastWriteTimeUtc(temporary, modified);
                File.SetLastAccessTimeUtc(temporary, accessed);
                token.ThrowIfCancellationRequested();
                File.Move(temporary, target, overwrite);
                return target;
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }, token);
}
