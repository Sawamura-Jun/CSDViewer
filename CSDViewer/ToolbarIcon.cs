using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace CSDViewer;

/// <summary>フォントの行高ではなく、字形の実寸に合わせてアイコンを中央に描画する。</summary>
public sealed class ToolbarIcon : FrameworkElement
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string),
        typeof(ToolbarIcon), new FrameworkPropertyMetadata(string.Empty,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    // ボタンからFluentテーマの前景色を引き継ぐ。
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(ToolbarIcon),
        new FrameworkPropertyMetadata(Brushes.White,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    private Geometry? icon;

    protected override Size MeasureOverride(Size availableSize)
    {
        var text = new FormattedText(Glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(ViewerSettings.ToolbarIconFontFamily), ViewerSettings.ToolbarIconSize, Foreground,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        icon = text.BuildGeometry(new Point());
        icon.Freeze();
        return icon.Bounds.IsEmpty ? new Size() : icon.Bounds.Size;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (icon is null || icon.Bounds.IsEmpty)
            return;

        Rect bounds = icon.Bounds;
        drawingContext.PushTransform(new TranslateTransform((ActualWidth - bounds.Width) / 2 - bounds.X,
            (ActualHeight - bounds.Height) / 2 - bounds.Y));
        drawingContext.DrawGeometry(Foreground, null, icon);
        drawingContext.Pop();
    }
}
