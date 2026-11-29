using System.IO;

namespace CSDViewer.Tests;

public sealed class DesktopFileSaveTests : IDisposable
{
    private readonly string directory = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"CSDViewer-save-tests-{Guid.NewGuid():N}")).FullName;

    [Theory]
    [InlineData("複数ページ文書.xdw")]
    [InlineData("複数文書バインダー.xbd")]
    public async Task Copy_StoresEveryByteAndModifiedTime(string fileName)
    {
        string source = Path.Combine(directory, fileName);
        string target = Path.Combine(Directory.CreateDirectory(Path.Combine(directory, "Desktop")).FullName, fileName);
        byte[] contents = new byte[ViewerSettings.DesktopSaveBufferSize * 2 + 37];
        new Random(123).NextBytes(contents);
        await File.WriteAllBytesAsync(source, contents);
        DateTime modified = new(2026, 10, 1, 1, 2, 3, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, modified);

        Assert.Equal(target, await DesktopFileSave.CopyAsync(source, target, overwrite: false));
        Assert.Equal(contents, await File.ReadAllBytesAsync(target));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(target));
        Assert.Equal(contents, await File.ReadAllBytesAsync(source));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(source));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(target)!));
    }

    [Fact]
    public async Task Copy_OnlyReplacesExistingFileWhenOverwriteIsAllowed()
    {
        string source = Path.Combine(directory, "source.xdw");
        string target = Path.Combine(directory, "target.xdw");
        byte[] contents = [1, 2, 3];
        byte[] existing = [4, 5, 6];
        await File.WriteAllBytesAsync(source, contents);
        await File.WriteAllBytesAsync(target, existing);

        // 保存先の確認後に別の処理が同名ファイルを作った場合も、その内容を守る。
        await Assert.ThrowsAsync<IOException>(() => DesktopFileSave.CopyAsync(source, target, overwrite: false));
        Assert.Equal(existing, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));

        Assert.Equal(target, await DesktopFileSave.CopyAsync(source, target, overwrite: true));
        Assert.Equal(contents, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public async Task Copy_SamePathKeepsOriginalAndCancelledCopyKeepsDestination()
    {
        string source = Path.Combine(directory, "source.xdw");
        string target = Path.Combine(directory, "target.xdw");
        byte[] contents = [1, 2, 3];
        byte[] existing = [4, 5, 6];
        await File.WriteAllBytesAsync(source, contents);
        await File.WriteAllBytesAsync(target, existing);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Equal(source, await DesktopFileSave.CopyAsync(source, source, overwrite: true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DesktopFileSave.CopyAsync(source, target, overwrite: true, cancellation.Token));
        Assert.Equal(contents, await File.ReadAllBytesAsync(source));
        Assert.Equal(existing, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
