using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace CSDViewer;

public partial class MainWindow
{
    private const int WindowMovingMessage = 0x0216;
    private const int WindowSizingMessage = 0x0214;
    private const int ExitSizeMoveMessage = 0x0232;

    private HwndSource? syncWindowSource;
    private bool applyingSyncBounds;
    private Size? minimumSizeBeforeSync;
    private Size? sizeBeforeSync;
    private Size arrangedSyncSize;
    private Rect captionDragStart = Rect.Empty;
    private Point captionDragPointer;
    private double captionDragAnchorY;
    private Size? captionDragRestoreSize;

    private bool IsSyncArranged => sizeBeforeSync is not null && WindowState == WindowState.Normal;
    private bool IsInActiveSyncLayout => IsSyncArranged && SyncPartner?.IsSyncArranged == true;

    internal void ArrangeForSync(Rect bounds)
    {
        applyingSyncBounds = true;
        try
        {
            // 最大化中にSyncを始めても、タイトルバーをドラッグすると元の通常サイズに戻る。
            sizeBeforeSync ??= WindowState != WindowState.Normal && !RestoreBounds.IsEmpty
                ? RestoreBounds.Size : new Size(ActualWidth, ActualHeight);
            minimumSizeBeforeSync ??= new Size(MinWidth, MinHeight);
            AdjustSyncMinimumSize(bounds);
            WindowState = WindowState.Normal;
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowScreen.SetPixelBounds(windowHandle, bounds);
            UpdateLayout();

            // モニター間を移動した後のDPIと表示枠で再計算する。
            AdjustSyncMinimumSize(bounds);
            WindowScreen.SetPixelBounds(windowHandle, WindowScreen.GetOuterPixelBounds(windowHandle, bounds));
            UpdateLayout();
            arrangedSyncSize = new Size(ActualWidth, ActualHeight);
            FitWheelZoomButton.IsChecked = false;
            FitPageLocally(resizeWindow: false);
        }
        finally
        {
            applyingSyncBounds = false;
        }
    }

    private void AdjustSyncMinimumSize(Rect bounds)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        MinWidth = Math.Min(ViewerSettings.SyncMinimumWindowWidth, bounds.Width / dpi.DpiScaleX);
        if (minimumSizeBeforeSync is { } minimum)
            MinHeight = Math.Min(minimum.Height, bounds.Height / dpi.DpiScaleY);
    }

    internal void ClearSyncPlacement()
    {
        sizeBeforeSync = null;
        EndCaptionDrag();
        RestoreSyncMinimumSize();
    }

    private void RestoreSyncMinimumSize()
    {
        if (minimumSizeBeforeSync is not { } minimum)
            return;

        minimumSizeBeforeSync = null;
        MinWidth = minimum.Width;
        MinHeight = minimum.Height;
    }

    private void CheckSyncPlacementSize(Size size)
    {
        if (sizeBeforeSync is not null && (Math.Abs(size.Width - arrangedSyncSize.Width) > ViewerSettings.SyncWindowSizeTolerance
            || Math.Abs(size.Height - arrangedSyncSize.Height) > ViewerSettings.SyncWindowSizeTolerance))
        {
            sizeBeforeSync = null;
            EndCaptionDrag();
        }
    }

    private void EndCaptionDrag()
    {
        captionDragStart = Rect.Empty;
        captionDragRestoreSize = null;
    }

    private nint SyncWindowHook(nint handle, int message, nint wParam, nint lParam, ref bool handled)
    {
        // タイトルバーのドラッグはWPFのマウスイベントに届かないため、Win32の通知を使う。
        switch (message)
        {
            case (int)NonClientLeftButtonDownMessage when wParam == CaptionHitTest:
                if (!IsSyncArranged)
                    break;

                captionDragStart = WindowScreen.GetPixelBounds(handle);
                long packed = lParam.ToInt64();
                // 16ビットの符号付き座標を使い、原点より左や上にある画面も扱う。
                captionDragPointer = new Point((short)packed, (short)(packed >> 16));
                if (!captionDragStart.IsEmpty)
                    captionDragAnchorY = Math.Max(0, captionDragPointer.Y - captionDragStart.Top) / VisualTreeHelper.GetDpi(this).DpiScaleY;
                break;
            case WindowMovingMessage when !captionDragStart.IsEmpty && lParam != 0:
                if (!GetCursorPos(out var cursor))
                    break;

                Rect proposed = Marshal.PtrToStructure<WindowScreen.NativeRect>(lParam).ToRect();
                if (!TryRestoreDraggedWindow(handle, proposed, new Point(cursor.X, cursor.Y), lParam))
                    break;

                handled = true;
                return 1;
            case WindowSizingMessage:
                sizeBeforeSync = null;
                EndCaptionDrag();
                break;
            case ExitSizeMoveMessage:
                EndCaptionDrag();
                spreadController.ScheduleView(this);
                break;
        }

        return 0;
    }

    private bool TryRestoreDraggedWindow(nint handle, Rect proposed, Point pointer, nint movingBounds)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        bool firstMove = captionDragRestoreSize is null;
        if (firstMove)
        {
            double dx = Math.Max(Math.Abs(proposed.Left - captionDragStart.Left), Math.Abs(pointer.X - captionDragPointer.X));
            double dy = Math.Max(Math.Abs(proposed.Top - captionDragStart.Top), Math.Abs(pointer.Y - captionDragPointer.Y));
            if (dx < SystemParameters.MinimumHorizontalDragDistance * dpi.DpiScaleX
                && dy < SystemParameters.MinimumVerticalDragDistance * dpi.DpiScaleY)
                return false;

            captionDragRestoreSize = sizeBeforeSync;
            sizeBeforeSync = null;
        }

        if (captionDragRestoreSize is not { } size)
            return false;

        double width = Math.Round(size.Width * dpi.DpiScaleX);
        double height = Math.Round(size.Height * dpi.DpiScaleY);
        double anchorX = Math.Clamp((captionDragPointer.X - captionDragStart.Left) / captionDragStart.Width, 0, 1);
        var restored = new Rect(Math.Round(pointer.X - width * anchorX),
            Math.Round(pointer.Y - captionDragAnchorY * dpi.DpiScaleY), width, height);
        applyingSyncBounds = true;
        try
        {
            if (firstMove)
                RestoreSyncMinimumSize();

            // Windowsの移動ループにも元の寸法を渡し、左右配置の寸法に戻されるのを防ぐ。
            Marshal.StructureToPtr(new WindowScreen.NativeRect(restored), movingBounds, false);
            WindowScreen.SetPixelBounds(handle, restored);
        }
        finally
        {
            applyingSyncBounds = false;
        }

        UpdatePanCursor();
        SyncPartner?.UpdatePanCursor();
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
}
