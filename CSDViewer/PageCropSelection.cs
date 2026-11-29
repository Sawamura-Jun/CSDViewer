using System.Windows;

namespace CSDViewer;

// 角の操作は、左右どちらかの辺と上下どちらかの辺の組み合わせで表す。
[Flags]
internal enum CropHit
{
    None = 0, Inside = 1, Left = 2, Top = 4, Right = 8, Bottom = 16, NewSelection = 32
}

internal sealed class PageCropSelection
{
    private Point pressPosition;
    private Point startPagePosition;
    private Rect startRectangle;
    private bool hasMoved;

    // ズームやパンで切り抜く箇所がずれないよう、回転前のページ座標で保持する。
    internal Rect Rectangle { get; private set; } = Rect.Empty;
    internal bool HasSelection => !Rectangle.IsEmpty && Rectangle.Width > 0 && Rectangle.Height > 0;
    internal CropHit Mode { get; private set; }
    internal bool IsDragging => Mode != CropHit.None;

    internal bool BeginSelection(Point position, PageViewport viewport)
    {
        Rect visible = viewport.VisiblePageBounds;
        if (IsDragging || visible.IsEmpty || visible.Width == 0 || visible.Height == 0)
            return false;

        BeginDrag(CropHit.NewSelection, position, viewport.ViewToPage(Clamp(position, visible)));
        return true;
    }

    internal bool BeginAdjustment(Point position, PageViewport viewport)
    {
        CropHit hit = HitTest(position, viewport);
        if (IsDragging || hit == CropHit.None)
            return false;

        BeginDrag(hit, position, viewport.ViewToPage(position));
        return true;
    }

    private void BeginDrag(CropHit mode, Point position, Point pagePosition)
    {
        Mode = mode;
        pressPosition = position;
        startPagePosition = pagePosition;
        startRectangle = Rectangle;
        hasMoved = false;
    }

    internal void Update(Point position, PageViewport viewport)
    {
        Rect visible = viewport.VisiblePageBounds;
        if (!IsDragging || visible.IsEmpty)
            return;

        Vector movement = position - pressPosition;
        hasMoved |= Math.Max(Math.Abs(movement.X), Math.Abs(movement.Y)) >= ViewerSettings.CropDragStartDistance;
        if (!hasMoved)
            return;

        Rect bounds = viewport.PageBounds;
        if (Mode == CropHit.NewSelection)
        {
            Point current = viewport.ViewToPage(Clamp(position, visible));
            Rectangle = Rect.Intersect(new Rect(startPagePosition, current), bounds);
        }
        else if (Mode == CropHit.Inside)
        {
            Vector delta = viewport.ViewToPage(position) - startPagePosition;
            Rectangle = new Rect(
                Math.Clamp(startRectangle.X + delta.X, 0, bounds.Width - startRectangle.Width),
                Math.Clamp(startRectangle.Y + delta.Y, 0, bounds.Height - startRectangle.Height),
                startRectangle.Width, startRectangle.Height);
        }
        else
        {
            // 回転中も画面上の辺をそのままドラッグできるよう、調整後にページ座標へ戻す。
            Rect startView = viewport.GetViewBounds(startRectangle);
            Point view = Clamp(position, viewport.GetViewBounds(bounds));
            double left = Mode.HasFlag(CropHit.Left) ? view.X : startView.Left;
            double right = Mode.HasFlag(CropHit.Right) ? view.X : startView.Right;
            double top = Mode.HasFlag(CropHit.Top) ? view.Y : startView.Top;
            double bottom = Mode.HasFlag(CropHit.Bottom) ? view.Y : startView.Bottom;
            Rectangle = Rect.Intersect(new Rect(viewport.ViewToPage(new Point(left, top)),
                viewport.ViewToPage(new Point(right, bottom))), bounds);
        }
    }

    internal bool End(Point position, PageViewport viewport)
    {
        if (!IsDragging)
            return false;

        Update(position, viewport);
        bool save = Mode == CropHit.Inside && !hasMoved;
        bool clear = Mode == CropHit.NewSelection && !hasMoved;
        Mode = CropHit.None;
        Rect view = viewport.GetViewBounds(Rectangle);
        if (clear || view.IsEmpty || view.Width < ViewerSettings.CropMinimumViewSize
            || view.Height < ViewerSettings.CropMinimumViewSize)
            Clear();

        return save && HasSelection;
    }

    internal void CancelDrag()
    {
        if (IsDragging)
        {
            Rectangle = startRectangle;
            Mode = CropHit.None;
        }
    }

    internal void Clear()
    {
        Rectangle = Rect.Empty;
        Mode = CropHit.None;
    }

    internal CropHit HitTest(Point position, PageViewport viewport)
    {
        if (!HasSelection || !viewport.VisiblePageBounds.Contains(position))
            return CropHit.None;

        Rect view = viewport.GetViewBounds(Rectangle);
        double grab = ViewerSettings.CropEdgeGrabWidth / 2;
        Rect outer = Rect.Inflate(view, grab, grab);
        if (!outer.Contains(position))
            return CropHit.None;

        CropHit hit = CropHit.None;
        if (Math.Abs(position.X - view.Left) <= grab) hit |= CropHit.Left;
        else if (Math.Abs(position.X - view.Right) <= grab) hit |= CropHit.Right;
        if (Math.Abs(position.Y - view.Top) <= grab) hit |= CropHit.Top;
        else if (Math.Abs(position.Y - view.Bottom) <= grab) hit |= CropHit.Bottom;
        return hit == CropHit.None && view.Contains(position) ? CropHit.Inside : hit;
    }

    private static Point Clamp(Point position, Rect bounds) => new(
        Math.Clamp(position.X, bounds.Left, bounds.Right), Math.Clamp(position.Y, bounds.Top, bounds.Bottom));
}
