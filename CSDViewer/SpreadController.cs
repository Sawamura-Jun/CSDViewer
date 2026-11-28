using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;

namespace CSDViewer;

internal sealed class SpreadController
{
    // 同じUIスレッドのウィンドウを組にし、別のDispatcherの画面には触れない。
    private static readonly ConditionalWeakTable<Dispatcher, SpreadController> Controllers = new();
    private readonly List<MainWindow> windows = [];
    private readonly DispatcherTimer syncTimer;
    private MainWindow? left;
    private MainWindow? right;
    private MainWindow? pendingSource;
    private bool enabled;
    private bool isNavigating;
    internal bool IsCreatingDiff { get; set; }

    private SpreadController(Dispatcher dispatcher)
    {
        syncTimer = new DispatcherTimer(DispatcherPriority.Input, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(ViewerSettings.SyncViewIntervalMilliseconds)
        };
        syncTimer.Tick += (_, _) =>
        {
            var source = pendingSource;
            CancelPendingView();
            if (source is not null && CanInteract(source) && source.SyncViewState is { } state)
                GetPartner(source)?.ApplySyncView(state);
        };
    }

    internal static SpreadController ForDispatcher(Dispatcher dispatcher) => Controllers.GetValue(dispatcher, d => new(d));

    internal void Register(MainWindow window) => windows.Add(window);

    internal void Unregister(MainWindow window)
    {
        if (GetPairedWindow(window) is not null)
            ClearPair();

        windows.Remove(window);
    }

    private MainWindow? GetPairedWindow(MainWindow window) => window == left ? right : window == right ? left : null;

    internal MainWindow? GetPartner(MainWindow window) => enabled ? GetPairedWindow(window) : null;

    internal MainWindow? NearestDocumentWindow(MainWindow source, string outputPath)
    {
        Point center = WindowScreen.GetPixelCenter(source);
        return windows.Where(window => window != source && window.IsVisible && window.WindowState != WindowState.Minimized
                && window.DiffDocumentPath is { } path && !string.Equals(path, outputPath, StringComparison.OrdinalIgnoreCase))
            .Select(window => (Window: window, Center: WindowScreen.GetPixelCenter(window)))
            .OrderBy(candidate => (candidate.Center - center).LengthSquared)
            .ThenBy(candidate => Math.Abs(candidate.Center.X - center.X))
            .Select(candidate => candidate.Window)
            .FirstOrDefault();
    }

    internal MainWindow[] FindDocumentWindows(string path) => windows.Where(window =>
        string.Equals(window.DiffDocumentPath, path, StringComparison.OrdinalIgnoreCase)).ToArray();

    internal bool CanInteract(MainWindow window) => !window.IsSyncBusy
        && (GetPartner(window) is not { } partner || (!isNavigating && !partner.IsSyncBusy));

    internal void Toggle(MainWindow source)
    {
        source.SetSyncEnabled(GetPartner(source) is not null);
        if (!source.IsVisible || !CanInteract(source) || isNavigating)
            return;

        var partner = GetPairedWindow(source);
        if (partner is not null && enabled)
        {
            SetEnabled(false);
            ShowStatus("Syncを解除しました。");
            return;
        }

        Point center = WindowScreen.GetPixelCenter(source);
        var screen = WindowScreen.ScreenAt(center);
        partner ??= windows.Where(window => window != source && window.IsVisible && window.WindowState != WindowState.Minimized)
            .Select(window => (Window: window, Center: WindowScreen.GetPixelCenter(window)))
            .Where(candidate => screen.Bounds.Contains((int)candidate.Center.X, (int)candidate.Center.Y))
            .OrderBy(candidate => (candidate.Center - center).LengthSquared)
            .ThenBy(candidate => Math.Abs(candidate.Center.X - center.X))
            .Select(candidate => candidate.Window).FirstOrDefault();

        if (partner is null)
        {
            source.UpdateSyncStatus("Syncには同じモニター上に2つのウィンドウが必要です。");
            return;
        }

        if (partner.IsSyncBusy)
        {
            source.UpdateSyncStatus("もう一方のウィンドウの処理が終わってからSyncを有効にしてください。");
            return;
        }

        if (GetPairedWindow(source) is null)
        {
            ClearPair();
            double partnerX = WindowScreen.GetPixelCenter(partner).X;
            bool sourceIsLeft = center.X < partnerX || (center.X == partnerX && windows.IndexOf(source) < windows.IndexOf(partner));
            (left, right) = sourceIsLeft ? (source, partner) : (partner, source);
        }

        SetEnabled(true);
        var work = screen.WorkingArea;
        int halfWidth = work.Width / 2;
        // 左右が同じ境界を使うよう、奇数幅やDPIを含めて物理ピクセルで分割する。
        left!.ArrangeForSync(new Rect(work.Left, work.Top, halfWidth, work.Height));
        right!.ArrangeForSync(new Rect(work.Left + halfWidth, work.Top, work.Width - halfWidth, work.Height));
        left.UpdateSyncControls();
        right.UpdateSyncControls();
        ShowStatus("Syncを有効にしました。");
        partner.Activate();
        source.Activate();
    }

    internal void RefreshControls(MainWindow changed)
    {
        changed.UpdateSyncControls();
        if (GetPartner(changed) is { } partner)
        {
            if (changed.IsSyncBusy)
                CancelPendingView();
            partner.UpdateSyncControls();
        }
    }

    internal void ScheduleView(MainWindow source)
    {
        if (GetPartner(source) is null || !CanInteract(source))
            return;

        // 連続入力中は最後の表示状態だけを約60fpsで相手へ送る。
        pendingSource = source;
        if (!syncTimer.IsEnabled)
            syncTimer.Start();
    }

    internal async Task NavigateAsync(MainWindow source, int step, bool moveFile)
    {
        if (!CanInteract(source))
            return;

        if (GetPartner(source) is not { } partner)
        {
            await source.NavigateLocallyAsync(step, moveFile);
            return;
        }

        CancelPendingView();
        isNavigating = true;
        RefreshControls(source);
        try
        {
            // 先頭や末尾に達した側はそのままにし、移動できる側だけを進める。
            await Task.WhenAll(source.NavigateLocallyAsync(step, moveFile), partner.NavigateLocallyAsync(step, moveFile));
        }
        finally
        {
            isNavigating = false;
            RefreshControls(source);
        }
    }

    internal void Fit(MainWindow source)
    {
        if (!CanInteract(source))
            return;

        CancelPendingView();
        source.FitPageLocally();
        GetPartner(source)?.FitPageLocally();
    }

    internal void Rotate(MainWindow source, int step)
    {
        if (!CanInteract(source))
            return;

        CancelPendingView();
        source.RotatePageLocally(step);
        GetPartner(source)?.RotatePageLocally(step);
    }

    internal void Close(MainWindow source)
    {
        if (GetPartner(source) is { } partner)
        {
            ClearPair();
            partner.Close();
        }
        source.Close();
    }

    private void SetEnabled(bool value)
    {
        CancelPendingView();
        enabled = value;
        left?.SetSyncEnabled(value);
        right?.SetSyncEnabled(value);
    }

    private void ClearPair()
    {
        SetEnabled(false);
        left?.ClearSyncPlacement();
        right?.ClearSyncPlacement();
        left = right = null;
    }

    private void ShowStatus(string message)
    {
        left?.UpdateSyncStatus(message);
        right?.UpdateSyncStatus(message);
    }

    private void CancelPendingView()
    {
        pendingSource = null;
        syncTimer.Stop();
    }
}
