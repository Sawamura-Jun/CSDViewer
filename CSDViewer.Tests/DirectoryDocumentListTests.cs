using System.IO;

namespace CSDViewer.Tests;

public class DirectoryDocumentListTests
{
    [Fact]
    public void Read_SortsSupportedFilesByNameWithoutWrappingOrReachingSubfolders()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("CSDViewer-navigation-");
        try
        {
            string[] names = ["10.xdw", "2.XDW", "A.xbd", "b.XBD"];
            foreach (string name in names.Append("0.txt"))
                File.WriteAllBytes(Path.Combine(folder.FullName, name), []);
            var subfolder = folder.CreateSubdirectory("3.xdw");
            File.WriteAllBytes(Path.Combine(subfolder.FullName, "1.xbd"), []);

            var documents = DirectoryDocumentList.Read(folder.FullName, CancellationToken.None);
            Assert.NotNull(documents);
            for (int index = 0; index < names.Length; index++)
            {
                string lowerName = names[index].ToLowerInvariant();
                Assert.Equal(index > 0 ? Path.Combine(folder.FullName, names[index - 1]) : null,
                    documents.GetNeighbor(lowerName, -1));
                Assert.Equal(index + 1 < names.Length ? Path.Combine(folder.FullName, names[index + 1]) : null,
                    documents.GetNeighbor(lowerName, 1));
            }
            Assert.Null(documents.GetNeighbor("absent.xdw", 1));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Read_ReturnsNoSnapshotForAnUnavailableFolderAndObservesCancellation()
    {
        string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.Null(DirectoryDocumentList.Read(folder, CancellationToken.None));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => DirectoryDocumentList.Read(folder, cancellation.Token));
    }

    [Fact]
    public async Task Cache_ReusesInProgressAndCompletedReadsUntilExplicitRefresh()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        using var cache = new DirectoryDocumentListCache((_, _) =>
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                started.SetResult();
                release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            }
            return null;
        });

        string folder = Path.GetTempPath();
        var pending = cache.GetAsync(folder, refresh: false);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(pending.IsCompleted);
            Assert.Same(pending, cache.GetAsync(folder.ToUpperInvariant(), refresh: false));
        }
        finally
        {
            release.SetResult();
        }

        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(pending, cache.GetAsync(folder, refresh: false));
        await cache.GetAsync(folder, refresh: true).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task Cache_StopsWaitingForAnOldFolderEvenWhileItsNetworkReadIsBlocked()
    {
        string first = Path.Combine(Path.GetTempPath(), "first");
        string second = Path.Combine(Path.GetTempPath(), "second");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cache = new DirectoryDocumentListCache((folder, _) =>
        {
            if (folder == first)
            {
                // OSのファイル列挙が、キャンセルできないネットワーク応答を待つ状態を再現する。
                started.SetResult();
                release.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            }
            return null;
        });

        var old = cache.GetAsync(first, refresh: false);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var current = cache.GetAsync(second, refresh: false);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old.WaitAsync(TimeSpan.FromSeconds(5)));
            await current.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(current, cache.CurrentLoad);
        }
        finally
        {
            release.SetResult();
        }
    }
}
