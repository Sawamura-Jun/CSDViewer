using System.Windows;

namespace CSDViewer;

internal static class WindowSizing
{
    internal static bool IsLandscape(Size pageSize) => pageSize.Width >= pageSize.Height;

    internal static Rect StartupBounds(Size pageSize, Size chromeSize, Size minimumSize, Size monitorSize, Rect workArea,
        int startupIndex = 0)
    {
        double maxWidth = Math.Max(minimumSize.Width, workArea.Width);
        double maxHeight = Math.Max(minimumSize.Height, workArea.Height);
        double width;
        double height;
        // 基準側は枠を含む寸法、もう一方はページ表示領域の縦横比から求める。
        if (IsLandscape(pageSize))
        {
            width = Math.Clamp(monitorSize.Width * ViewerSettings.StartupLandscapeWindowWidthRatio, minimumSize.Width, maxWidth);
            height = Math.Max(1, width - chromeSize.Width) * pageSize.Height / pageSize.Width + chromeSize.Height;
        }
        else
        {
            height = Math.Clamp(monitorSize.Height * ViewerSettings.StartupPortraitWindowHeightRatio, minimumSize.Height, maxHeight);
            width = Math.Max(1, height - chromeSize.Height) * pageSize.Width / pageSize.Height + chromeSize.Width;
        }

        var size = new Size(Math.Clamp(width, minimumSize.Width, maxWidth), Math.Clamp(height, minimumSize.Height, maxHeight));
        return StartupPlacement(size, workArea, startupIndex);
    }

    internal static Rect StartupPlacement(Size size, Rect workArea, int startupIndex)
    {
        var center = new Point(workArea.Left + workArea.Width / 2, workArea.Top + workArea.Height / 2);
        Rect bounds = CenteredBounds(center, size, workArea);
        if (startupIndex == 0)
            return bounds;

        double rightSpace = Math.Max(0, workArea.Right - bounds.Right);
        double bottomSpace = Math.Max(0, workArea.Bottom - bounds.Bottom);
        double step = ViewerSettings.StartupWindowCascadeStep;
        // 片方が画面端に達してももう一方をずらし、両方が端に達したら次は中央に戻す。
        int slotCount = 1 + (int)Math.Ceiling(Math.Max(rightSpace, bottomSpace) / step);
        double offset = (startupIndex % slotCount) * step;
        bounds.Offset(Math.Min(offset, rightSpace), Math.Min(offset, bottomSpace));
        return bounds;
    }

    internal static Size GetWheelSize(Size currentSize, Size viewportSize, Size minimumSize, Size maximumSize, int delta)
    {
        // ツールバーなどの寸法を除いたページ表示領域を、CSTViewerと同じ刻みで拡大縮小する。
        double chromeWidth = Math.Max(0, currentSize.Width - viewportSize.Width);
        double chromeHeight = Math.Max(0, currentSize.Height - viewportSize.Height);
        double minWidth = Math.Max(1, minimumSize.Width - chromeWidth);
        double minHeight = Math.Max(1, minimumSize.Height - chromeHeight);
        double maxWidth = Math.Max(minWidth, maximumSize.Width - chromeWidth);
        double maxHeight = Math.Max(minHeight, maximumSize.Height - chromeHeight);
        double steps = Math.Max(1, Math.Floor(Math.Abs((double)delta) / ViewerSettings.MouseWheelDeltaPerStep));
        double factor = Math.Pow(ViewerSettings.CtrlWheelWindowScaleFactor, delta > 0 ? steps : -steps);

        if (delta < 0)
        {
            // 先に最小寸法へ達する辺に合わせ、縮小前の表示領域の縦横比を保つ。
            double minimumScale = Math.Max(minWidth / viewportSize.Width, minHeight / viewportSize.Height);
            if (minimumScale >= 1)
                return currentSize;
            factor = Math.Max(factor, minimumScale);
        }

        return new Size(
            Math.Clamp(Math.Round(viewportSize.Width * factor), minWidth, maxWidth) + chromeWidth,
            Math.Clamp(Math.Round(viewportSize.Height * factor), minHeight, maxHeight) + chromeHeight);
    }

    internal static Rect CenteredBounds(Point center, Size size, Rect workArea)
    {
        double left = Math.Clamp(center.X - size.Width / 2, workArea.Left, Math.Max(workArea.Left, workArea.Right - size.Width));
        double top = Math.Clamp(center.Y - size.Height / 2, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - size.Height));
        return new Rect(new Point(left, top), size);
    }
}
