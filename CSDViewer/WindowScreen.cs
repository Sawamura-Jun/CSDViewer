using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Forms;

namespace CSDViewer;

internal static class WindowScreen
{
    private const uint DwmExtendedFrameBounds = 9;
    private const uint NoZOrderOrActivation = 0x0004 | 0x0010;
    private const uint AsyncWindowPlacement = 0x0004;
    private const uint ShowNormal = 1;
    private const uint ShowMaximized = 3;
    private const uint ShowWithoutActivation = 4;
    private static readonly nint PerMonitorDpiAwareness = -4;

    internal static Rect GetPixelBounds(nint handle) => GetWindowRect(handle, out var bounds) ? bounds.ToRect() : Rect.Empty;

    internal static Point GetPixelCenter(Window window)
    {
        Rect bounds = GetPixelBounds(new WindowInteropHelper(window).Handle);
        return bounds.IsEmpty ? new Point() : new Point(
            Math.Floor(bounds.Left + bounds.Width / 2), Math.Floor(bounds.Top + bounds.Height / 2));
    }

    internal static Screen ScreenAt(Point pixel) => Screen.FromPoint(new System.Drawing.Point((int)pixel.X, (int)pixel.Y));

    internal static Rect GetOuterPixelBounds(nint handle, Rect visibleBounds)
    {
        if (!GetWindowRect(handle, out var outer) || DwmGetWindowAttribute(handle, DwmExtendedFrameBounds,
            out var frame, Marshal.SizeOf<NativeRect>()) < 0 || frame.Right <= frame.Left || frame.Bottom <= frame.Top)
            return visibleBounds;

        // DWMの表示枠と実際のウィンドウ枠の差を補正し、左右に隙間ができないようにする。
        return new Rect(visibleBounds.Left + outer.Left - frame.Left, visibleBounds.Top + outer.Top - frame.Top,
            visibleBounds.Width + frame.Left - outer.Left + outer.Right - frame.Right,
            visibleBounds.Height + frame.Top - outer.Top + outer.Bottom - frame.Bottom);
    }

    internal static void SetPixelBounds(nint handle, Rect bounds) => SetWindowPos(handle, 0,
        (int)bounds.Left, (int)bounds.Top, (int)bounds.Width, (int)bounds.Height, NoZOrderOrActivation);

    internal static WindowPlacement? GetPlacement(nint handle)
    {
        var placement = new WindowPlacement { Length = (uint)Marshal.SizeOf<WindowPlacement>() };
        // モニターの拡大率が異なっても、取得と適用を同じ物理ピクセル単位で行う。
        nint previousDpiContext = SetThreadDpiAwarenessContext(PerMonitorDpiAwareness);
        try
        {
            if (!GetWindowPlacement(handle, ref placement))
                return null;

            if (placement.ShowCommand == ShowNormal
                && (DwmGetWindowAttribute(handle, DwmExtendedFrameBounds, out var bounds, Marshal.SizeOf<NativeRect>()) >= 0
                    || GetWindowRect(handle, out bounds)))
            {
                // スナップ中も現在見えている枠を使い、作業領域を基準とする配置座標へ変換する。
                Screen screen = Screen.FromHandle(handle);
                Rect normalBounds = bounds.ToRect();
                normalBounds.Offset(screen.Bounds.Left - screen.WorkingArea.Left,
                    screen.Bounds.Top - screen.WorkingArea.Top);
                placement.NormalPosition = new NativeRect(normalBounds);
            }

            return placement;
        }
        finally
        {
            SetThreadDpiAwarenessContext(previousDpiContext);
        }
    }

    internal static bool ApplyPlacement(nint handle, WindowPlacement placement)
    {
        nint previousDpiContext = SetThreadDpiAwarenessContext(PerMonitorDpiAwareness);
        try
        {
            // 配置をビューアー側のスレッドに渡し、応答待ちで処理を止めない。
            placement.Flags = AsyncWindowPlacement;
            if (placement.ShowCommand == ShowNormal)
                placement.NormalPosition = new NativeRect(GetOuterPixelBounds(handle, placement.NormalPosition.ToRect()));
            if (placement.ShowCommand != ShowMaximized)
                placement.ShowCommand = ShowWithoutActivation;
            return SetWindowPlacement(handle, in placement);
        }
        finally
        {
            SetThreadDpiAwarenessContext(previousDpiContext);
        }
    }

    internal static Size GetClientSize(Window window)
    {
        // 表示前にHWNDを作り、枠を除いた領域を物理ピクセルからDIPへ変換する。
        IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
        if (!GetClientRect(handle, out var rectangle))
            return new Size(window.Width, window.Height);

        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        return new Size((rectangle.Right - rectangle.Left) / dpi.DpiScaleX, (rectangle.Bottom - rectangle.Top) / dpi.DpiScaleY);
    }

    internal static (Point Center, Rect WorkArea, Size MonitorSize) GetResizeArea(Window window, bool alignVisibleFrame = false)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(handle, out var outer))
            return (new Point(window.Left + window.ActualWidth / 2, window.Top + window.ActualHeight / 2),
                SystemParameters.WorkArea, new Size(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight));

        // モニターの選択と表示枠の比較には物理ピクセルを使い、WPFへ渡す座標をDIPに戻す。
        int centerX = outer.Left + (outer.Right - outer.Left) / 2;
        int centerY = outer.Top + (outer.Bottom - outer.Top) / 2;
        Screen screen = Screen.FromPoint(new System.Drawing.Point(centerX, centerY));
        var work = screen.WorkingArea;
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
                work.Width / dpi.DpiScaleX, work.Height / dpi.DpiScaleY),
            new Size(screen.Bounds.Width / dpi.DpiScaleX, screen.Bounds.Height / dpi.DpiScaleY));
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public int Left, Top, Right, Bottom;

        internal NativeRect(Rect bounds)
        {
            Left = (int)bounds.Left;
            Top = (int)bounds.Top;
            Right = (int)bounds.Right;
            Bottom = (int)bounds.Bottom;
        }

        internal readonly Rect ToRect() => new(Left, Top, Right - Left, Bottom - Top);
    }

    // Windows SDKの WINDOWPLACEMENT と同じ順序で配置する。POINTは32ビット整数2個。
    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowPlacement
    {
        internal uint Length, Flags, ShowCommand;
        internal int MinX, MinY, MaxX, MaxY;
        internal NativeRect NormalPosition;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(nint handle, ref WindowPlacement placement);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPlacement(nint handle, in WindowPlacement placement);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect bounds);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr handle, out NativeRect bounds);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr handle, uint attribute, out NativeRect bounds, int size);
}
