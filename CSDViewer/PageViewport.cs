using System.Windows;
using System.Windows.Media;

namespace CSDViewer;

internal sealed class PageViewport
{
    private Size pageSize;
    private Size viewportSize;
    internal bool IsFit { get; private set; } = true;
    internal double Scale { get; private set; } = 1;
    internal Point Offset { get; private set; }
    internal int Rotation { get; private set; }
    internal Size DisplayPageSize => GetDisplaySize(pageSize, Rotation);
    internal bool CanPan => !IsFit && CanTransform
        && (DisplayPageSize.Width * Scale > viewportSize.Width || DisplayPageSize.Height * Scale > viewportSize.Height);

    private bool CanTransform => pageSize.Width > 0 && pageSize.Height > 0
        && viewportSize.Width > 0 && viewportSize.Height > 0;

    internal Rect PageBounds => new(pageSize);
    internal Rect VisiblePageBounds => CanTransform
        ? Rect.Intersect(GetViewBounds(PageBounds), new Rect(viewportSize)) : Rect.Empty;

    internal Rect GetViewBounds(Rect bounds) => Rect.Transform(bounds, PageToView);

    private double FitScale => CalculateFitScale(DisplayPageSize, viewportSize);

    // 回転後のページを正の座標へ移す。
    private Matrix PageRotation => Rotation switch
    {
        1 => new Matrix(0, 1, -1, 0, pageSize.Height, 0),
        2 => new Matrix(-1, 0, 0, -1, pageSize.Width, pageSize.Height),
        3 => new Matrix(0, -1, 1, 0, 0, pageSize.Width),
        _ => Matrix.Identity
    };

    internal Matrix PageToView
    {
        get
        {
            Matrix matrix = PageRotation;
            matrix.Scale(Scale, Scale);
            matrix.Translate(Offset.X, Offset.Y);
            return matrix;
        }
    }

    internal static Size GetDisplaySize(Size size, int rotation) =>
        rotation % 2 == 0 ? size : new Size(size.Height, size.Width);

    internal static double CalculateFitScale(Size pageSize, Size viewportSize) =>
        Math.Min(ViewerSettings.MaximumZoomScale,
            Math.Min(viewportSize.Width / pageSize.Width, viewportSize.Height / pageSize.Height));

    internal void SetPageSize(Size size, int rotation = 0)
    {
        pageSize = size;
        SetRotation(rotation);
    }

    internal void SetRotation(int rotation)
    {
        Rotation = (rotation % 4 + 4) % 4;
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

    internal Point ViewToPage(Point point)
    {
        Matrix inverse = PageRotation;
        inverse.Invert();
        return inverse.Transform(new Point((point.X - Offset.X) / Scale, (point.Y - Offset.Y) / Scale));
    }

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
        SetZoom(anchor, targetScale, pageAnchor ?? ViewToPage(anchor));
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

    internal bool Reveal(Rect pageBounds)
    {
        if (!CanPan)
            return false;

        Rect bounds = GetViewBounds(pageBounds);
        if (new Rect(viewportSize).Contains(bounds))
            return false;

        return Pan(ViewCenter - new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
    }

    internal void Fit()
    {
        IsFit = true;
        if (!CanTransform)
            return;

        Scale = FitScale;
        Offset = new Point((viewportSize.Width - DisplayPageSize.Width * Scale) / 2,
            (viewportSize.Height - DisplayPageSize.Height * Scale) / 2);
    }

    internal PageSyncState? GetSyncState()
    {
        if (!CanTransform)
            return null;

        // ページの寸法や向きが違っても対応する箇所を表示できるよう、元ページに対する割合で送る。
        Point center = ViewToPage(ViewCenter);
        return new PageSyncState(IsFit, Math.Max(1, Scale / FitScale),
            new Point(Math.Clamp(center.X / pageSize.Width, 0, 1), Math.Clamp(center.Y / pageSize.Height, 0, 1)));
    }

    internal bool ApplySyncState(PageSyncState state)
    {
        if (!CanTransform)
            return false;

        if (state.IsFit)
            Fit();
        else
            SetZoom(ViewCenter, Math.Min(ViewerSettings.MaximumZoomScale, FitScale * state.ZoomRatio),
                new Point(state.Center.X * pageSize.Width, state.Center.Y * pageSize.Height));

        return true;
    }

    private Point ViewCenter => new(viewportSize.Width / 2, viewportSize.Height / 2);

    private void SetZoom(Point anchor, double targetScale, Point pageAnchor)
    {
        Point rotatedAnchor = PageRotation.Transform(pageAnchor);
        Offset = new Point(anchor.X - rotatedAnchor.X * targetScale, anchor.Y - rotatedAnchor.Y * targetScale);
        Scale = targetScale;
        IsFit = false;
        ClampOffset();
    }

    private void ClampOffset() =>
        Offset = new Point(ClampAxis(Offset.X, DisplayPageSize.Width * Scale, viewportSize.Width),
            ClampAxis(Offset.Y, DisplayPageSize.Height * Scale, viewportSize.Height));

    private static double ClampAxis(double offset, double imageLength, double viewportLength) =>
        imageLength <= viewportLength ? (viewportLength - imageLength) / 2
            : Math.Clamp(offset, viewportLength - imageLength, 0);
}

internal readonly record struct PageSyncState(bool IsFit, double ZoomRatio, Point Center);
