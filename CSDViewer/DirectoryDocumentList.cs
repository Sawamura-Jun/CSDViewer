using System.IO;
using System.IO.Enumeration;

namespace CSDViewer;

/// <summary>同じフォルダーにある対応文書の、ファイル名順の一覧。</summary>
internal sealed class DirectoryDocumentList
{
    private readonly string directory;
    private readonly string[] names;
    private readonly Dictionary<string, int> indexes;

    private DirectoryDocumentList(string directory, string[] names, Dictionary<string, int> indexes)
    {
        this.directory = directory;
        this.names = names;
        this.indexes = indexes;
    }

    internal static DirectoryDocumentList? Read(string directory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // 通信をまとめて行い、列挙で得たファイル名と属性だけで対象を選ぶ。
            var options = new EnumerationOptions
            {
                BufferSize = ViewerSettings.DirectoryEnumerationBufferSize,
                AttributesToSkip = 0,
                IgnoreInaccessible = false
            };
            var files = new FileSystemEnumerable<string>(directory,
                (ref FileSystemEntry entry) => entry.FileName.ToString(), options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return !entry.IsDirectory && StartupDocumentPaths.IsSupported(entry.FileName);
                }
            };
            // CSTViewerと同じように、小文字化した名前を文字順で比較する。
            string[] names = files.OrderBy(name => name.ToLowerInvariant(), StringComparer.Ordinal).ToArray();
            cancellationToken.ThrowIfCancellationRequested();
            var indexes = new Dictionary<string, int>(names.Length, StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < names.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                indexes.TryAdd(names[index], index);
            }
            return new DirectoryDocumentList(directory, names, indexes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal string? GetNeighbor(string currentName, int step)
    {
        if (step is not (-1 or 1) || !indexes.TryGetValue(currentName, out int currentIndex))
            return null;

        int index = currentIndex + step;
        return index >= 0 && index < names.Length ? Path.Join(directory, names[index]) : null;
    }
}
