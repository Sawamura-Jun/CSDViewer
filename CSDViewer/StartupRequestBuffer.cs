namespace CSDViewer;

/// <summary>WPFの初期化中に届いた要求を、到着順でUIへ引き渡す。</summary>
internal sealed class StartupRequestBuffer
{
    private readonly Lock gate = new();
    private readonly Queue<string[]> pending = new();
    private Action<string[]>? receive;

    internal void Enqueue(string[] paths)
    {
        lock (gate)
        {
            if (receive is null)
                pending.Enqueue(paths);
            else
                receive(paths);
        }
    }

    internal void Attach(Action<string[]> receiver)
    {
        lock (gate)
        {
            receive = receiver;
            // 引き渡し中に届いた要求も同じロックで待たせ、到着順を維持する。
            while (pending.TryDequeue(out string[]? paths))
                receiver(paths);
        }
    }
}
