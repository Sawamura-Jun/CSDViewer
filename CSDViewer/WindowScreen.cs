using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Forms;

namespace CSDViewer;

internal static class WindowScreen
{
    private const uint DwmExtendedFrameBounds = 9;

    internal static (Point Center, Rect WorkArea) GetResizeArea(Window window, bool alignVisibleFrame)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(handle, out var outer))
            return (new Point(window.Left + window.ActualWidth / 2, window.Top + window.ActualHeight / 2),
                SystemParameters.WorkArea);

        // モニターの選択と表示枠の比較には物理ピクセルを使い、WPFへ渡す座標をDIPに戻す。
        int centerX = outer.Left + (outer.Right - outer.Left) / 2;
        int centerY = outer.Top + (outer.Bottom - outer.Top) / 2;
        var work = Screen.FromPoint(new System.Drawing.Point(centerX, centerY)).WorkingArea;
        if (alignVisibleFrame && DwmGetWindowAttribute(handle, DwmExtendedFrameBounds,
            out var frame, Marshal.SizeOf<NativeRect>()) >= 0 && frame.Right > frame.Left && frame.Bottom > frame.Top)
        {
            // 透明なリサイズ枠を作業領域の外側へ出し、見える枠を作業領域に合わせる。
            work = System.Drawing.Rectangle.FromLTRB(work.Left + outer.Left - frame.Left,
                work.Top + outer.Top - frame.Top, work.Right + outer.Right - frame.Right,
                work.Bottom + outer.Bottom - frame.Bottom);
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        return (new Point((outer.Left + outer.Right) / (2 * dpi.DpiScaleX),
                (outer.Top + outer.Bottom) / (2 * dpi.DpiScaleY)),
            new Rect(work.Left / dpi.DpiScaleX, work.Top / dpi.DpiScaleY,
                work.Width / dpi.DpiScaleX, work.Height / dpi.DpiScaleY));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect bounds);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr handle, uint attribute, out NativeRect bounds, int size);
}
