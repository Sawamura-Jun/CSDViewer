using System.Windows.Input;

namespace CSDViewer;

internal readonly record struct PageTurnOptions(CancellationToken KeyRelease, bool UseThumbnail);

public partial class MainWindow
{
    private bool useThumbnailsDuringPageTurn = ViewerSettings.DefaultUseThumbnailsDuringPageTurn;
    private Key heldPageTurnKey;
    private int pageTurnKeyDownAt;
    private CancellationTokenSource? pageTurnKeyHold;
    private CancellationToken pageTurnDetailHold;
    private CancellationTokenRegistration pageTurnDetailRelease;

    private bool IsPageTurnDetailHeld => pageTurnDetailHold.CanBeCanceled && !pageTurnDetailHold.IsCancellationRequested;

    internal void SetPageTurnThumbnails(bool enabled)
    {
        useThumbnailsDuringPageTurn = enabled;
        if (!enabled)
            EndPageTurnKeyHold();
    }

    internal PageTurnOptions TrackPageTurnKey(Key key, bool isRepeat, int timestamp)
    {
        if (!useThumbnailsDuringPageTurn)
            return default;

        if (!isRepeat)
        {
            EndPageTurnKeyHold();
            heldPageTurnKey = key;
            pageTurnKeyDownAt = timestamp;
            pageTurnKeyHold = new CancellationTokenSource();
        }

        if (pageTurnKeyHold is null || key != heldPageTurnKey)
            return default;

        // キーリピートの回数や間隔に依存せず、時刻の桁あふれをまたいでも押下時間を求める。
        uint heldMilliseconds = unchecked((uint)(timestamp - pageTurnKeyDownAt));
        return new PageTurnOptions(pageTurnKeyHold.Token, heldMilliseconds >= ViewerSettings.ThumbnailPageTurnHoldMilliseconds);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (e.Key == heldPageTurnKey)
            EndPageTurnKeyHold();

        base.OnPreviewKeyUp(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        EndPageTurnKeyHold();
        base.OnDeactivated(e);
    }

    private void EndPageTurnKeyHold()
    {
        if (pageTurnKeyHold is not { } hold)
            return;

        heldPageTurnKey = Key.None;
        pageTurnKeyHold = null;
        hold.Cancel();
        hold.Dispose();
    }

    private void SetPageTurnDetailHold(CancellationToken keyRelease)
    {
        pageTurnDetailRelease.Dispose();
        pageTurnDetailHold = keyRelease;
        // Sync先も同じキー解放を受け取り、最後に表示したページの詳細描画を予約する。
        pageTurnDetailRelease = IsPageTurnDetailHeld ? keyRelease.Register(() => ScheduleDetailRender()) : default;
    }
}
