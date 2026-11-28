using System.Windows;

namespace CSDViewer;

internal sealed class PageViewport
{
    private Size pageSize;
    private Size viewportSize;
    internal bool IsFit { get; private set; } = true;
    internal double Scale { get; private set; } = 1;
    internal Point Offset { get; private set; }
    internal bool CanPan => !IsFit && CanTransform
        && (pageSize.Width * Scale > viewportSize.Width || pageSize.Height * Scale > viewportSize.Height);

    private bool CanTransform => pageSize.Width > 0 && pageSize.Height > 0
        && viewportSize.Width > 0 && viewportSize.Height > 0;

    private double FitScale => CalculateFitScale(pageSize, viewportSize);

    internal static double CalculateFitScale(Size pageSize, Size viewportSize) =>
        Math.Min(ViewerSettings.MaximumZoomScale,
            Math.Min(viewportSize.Width / pageSize.Width, viewportSize.Height / pageSize.Height));

    internal void SetPageSize(Size size)
    {
        pageSize = size;
        Fit();
    }

    internal void Resize(Size size, bool preserveScale = false)
    {
        Size previousSize = viewportSize;
        viewportSize = size;
        if (!CanTransform)
            return;

        if (!preserveScale && (IsFit || Scale <= FitScale))
        {
            Fit();
            return;
        }

        Offset += new Vector((size.Width - previousSize.Width) / 2, (size.Height - previousSize.Height) / 2);
        ClampOffset();
    }

    internal void Zoom(Point anchor, int wheelDelta)
    {
        if (!CanTransform || wheelDelta == 0)
            return;

        double targetScale = GetWheelZoomScale(wheelDelta);
        double fitThreshold = wheelDelta < 0 ? FitScale * ViewerSettings.FitSnapToleranceRatio : FitScale;
        if (targetScale <= fitThreshold)
        {
            Fit();
            return;
        }

        ZoomToScale(anchor, targetScale);
    }

    internal double GetWheelZoomScale(int wheelDelta) => Math.Min(ViewerSettings.MaximumZoomScale,
        Scale * Math.Pow(ViewerSettings.WheelZoomFactor, wheelDelta / ViewerSettings.MouseWheelDeltaPerStep));

    internal Point ViewToPage(Point point) => new((point.X - Offset.X) / Scale, (point.Y - Offset.Y) / Scale);

    internal void ZoomToScale(Point anchor, double targetScale, Point? pageAnchor = null)
    {
        if (!CanTransform)
            return;

        if (targetScale <= FitScale)
        {
            Fit();
            return;
        }

        if (targetScale == Scale && pageAnchor is null)
            return;

        // マウス直下のページ座標が動かないように、倍率に合わせて画像の位置を補正する。
        Point pagePoint = pageAnchor ?? ViewToPage(anchor);
        Offset = new Point(anchor.X - pagePoint.X * targetScale, anchor.Y - pagePoint.Y * targetScale);
        Scale = targetScale;
        IsFit = false;
        ClampOffset();
    }

    internal bool Pan(Vector delta)
    {
        if (!CanPan)
            return false;

        Point previousOffset = Offset;
        Offset += delta;
        ClampOffset();
        return Offset != previousOffset;
    }

    internal void Fit()
    {
        IsFit = true;
        if (!CanTransform)
            return;

        Scale = FitScale;
        Offset = new Point((viewportSize.Width - pageSize.Width * Scale) / 2,
            (viewportSize.Height - pageSize.Height * Scale) / 2);
    }

    private void ClampOffset() =>
        Offset = new Point(ClampAxis(Offset.X, pageSize.Width * Scale, viewportSize.Width),
            ClampAxis(Offset.Y, pageSize.Height * Scale, viewportSize.Height));

    private static double ClampAxis(double offset, double imageLength, double viewportLength) =>
        imageLength <= viewportLength ? (viewportLength - imageLength) / 2
            : Math.Clamp(offset, viewportLength - imageLength, 0);
}
