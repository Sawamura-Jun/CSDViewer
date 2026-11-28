namespace CSDViewer;

/// <summary>ウィンドウごとに、表示中のフォルダーの一覧と取得処理を再利用する。</summary>
internal sealed class DirectoryDocumentListCache : IDisposable
{
    private readonly Func<string, CancellationToken, DirectoryDocumentList?> read;
    private string? directory;
    private CancellationTokenSource? cancellation;

    internal DirectoryDocumentListCache(Func<string, CancellationToken, DirectoryDocumentList?>? read = null) =>
        this.read = read ?? DirectoryDocumentList.Read;

    internal Task<DirectoryDocumentList?>? CurrentLoad { get; private set; }

    internal Task<DirectoryDocumentList?> GetAsync(string folder, bool refresh)
    {
        if (!refresh && string.Equals(folder, directory, StringComparison.OrdinalIgnoreCase) && CurrentLoad is { } load)
            return load;

        Clear();
        directory = folder;
        cancellation = new CancellationTokenSource();
        CancellationToken token = cancellation.Token;
        // OSの列挙がネットワーク応答を待っていても、画面側はすぐに待機を打ち切れる。
        CurrentLoad = Task.Run(() => read(folder, token), token).WaitAsync(token);
        return CurrentLoad;
    }

    private void Clear()
    {
        CurrentLoad = null;
        directory = null;
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;
    }

    public void Dispose() => Clear();
}
