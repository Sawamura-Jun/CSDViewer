using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CSDViewer;

/// <summary>常駐中の表示・起動設定・終了の操作を通知領域に用意する。</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Drawing.Icon _icon;
    private readonly Drawing.Font _font;
    private bool _disposed;

    public TrayIcon(Action openViewer, Func<bool> toggleDownsamplingQuality, Func<bool> togglePageTurnThumbnails,
        Action exitApplication)
    {
        // アイコンを埋め込みリソースから読み、配置先や単一ファイル発行に依存させない。
        using Stream stream = typeof(TrayIcon).Assembly.GetManifestResourceStream(ViewerSettings.TrayIconResourceName)
            ?? throw new InvalidOperationException("CSDViewerの通知領域アイコンが見つかりません。");
        using var sourceIcon = new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
        _icon = (Drawing.Icon)sourceIcon.Clone();
        // WPFのDIPとWindows Formsのptを換算し、本文と文字サイズを揃える。
        _font = new Drawing.Font(ViewerSettings.TrayMenuFontFamily, (float)(ViewerSettings.UiFontSize * 72 / 96));
        _menu = new Forms.ContextMenuStrip
        {
            Name = "TrayApplicationMenu",
            ShowImageMargin = false,
            Font = _font,
            ForeColor = Drawing.ColorTranslator.FromHtml(ViewerSettings.TrayMenuForeground),
            Renderer = new Forms.ToolStripProfessionalRenderer(new DarkMenuColors()) { RoundedEdges = false }
        };
        var openItem = new Forms.ToolStripMenuItem("CSDViewerを開く") { Name = "TrayOpenViewerMenuItem" };
        var switchLaunchViewerItem = new Forms.ToolStripMenuItem
        {
            Name = "TraySwitchLaunchViewerMenuItem"
        };
        var downsamplingQualityItem = new Forms.ToolStripMenuItem(DownsamplingQualityText(ViewerSettings.DefaultHighQualityDownsampling))
        {
            Name = "TrayToggleDownsamplingQualityMenuItem"
        };
        var pageTurnThumbnailsItem = new Forms.ToolStripMenuItem(PageTurnThumbnailsText(ViewerSettings.DefaultUseThumbnailsDuringPageTurn))
        {
            Name = "TrayTogglePageTurnThumbnailsMenuItem"
        };
        var exitItem = new Forms.ToolStripMenuItem("終了") { Name = "TrayExitApplicationMenuItem" };
        _menu.Opening += (_, _) => switchLaunchViewerItem.Text = StartupSettings.OpenInDocuWorksWithControl
            ? "起動先を切り替える（通常は CSDViewer、Ctrl＋クリックは DocuWorks Viewer）"
            : "起動先を切り替える（通常は DocuWorks Viewer、Ctrl＋クリックは CSDViewer）";
        openItem.Click += (_, _) => openViewer();
        switchLaunchViewerItem.Click += (_, _) =>
        {
            if (!StartupSettings.TrySetOpenInDocuWorksWithControl(!StartupSettings.OpenInDocuWorksWithControl))
                Forms.MessageBox.Show("起動先の設定を保存できませんでした。",
                    ViewerSettings.ApplicationName, Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
        };
        downsamplingQualityItem.Click += (_, _) => downsamplingQualityItem.Text = DownsamplingQualityText(toggleDownsamplingQuality());
        pageTurnThumbnailsItem.Click += (_, _) => pageTurnThumbnailsItem.Text = PageTurnThumbnailsText(togglePageTurnThumbnails());
        exitItem.Click += (_, _) => exitApplication();
        _menu.Items.Add(openItem);
        _menu.Items.Add(switchLaunchViewerItem);
        _menu.Items.Add(downsamplingQualityItem);
        _menu.Items.Add(pageTurnThumbnailsItem);
        _menu.Items.Add(exitItem);
        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = ViewerSettings.ApplicationTitle,
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) openViewer();
        };
    }

    private static string DownsamplingQualityText(bool highQuality) =>
        $"縮小品質を切り替える（操作停止後：{(highQuality ? "HighQuality" : "LowQuality")}）";

    private static string PageTurnThumbnailsText(bool useThumbnails) =>
        $"連続ページ送りの画像を切り替える（現在：{(useThumbnails ? "サムネイル" : "通常画質")}）";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _font.Dispose();
        _icon.Dispose();
    }

    // 通知領域のメニューも、ビューアーと同じダーク配色にする。
    private sealed class DarkMenuColors : Forms.ProfessionalColorTable
    {
        private static Drawing.Color Background => Drawing.ColorTranslator.FromHtml(ViewerSettings.TrayMenuBackground);
        private static Drawing.Color Hover => Drawing.ColorTranslator.FromHtml(ViewerSettings.TrayMenuHoverBackground);
        private static Drawing.Color Border => Drawing.ColorTranslator.FromHtml(ViewerSettings.TrayMenuBorder);
        public override Drawing.Color ToolStripDropDownBackground => Background;
        public override Drawing.Color ImageMarginGradientBegin => Background;
        public override Drawing.Color ImageMarginGradientMiddle => Background;
        public override Drawing.Color ImageMarginGradientEnd => Background;
        public override Drawing.Color MenuBorder => Border;
        public override Drawing.Color MenuItemBorder => Border;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color MenuItemPressedGradientBegin => Hover;
        public override Drawing.Color MenuItemPressedGradientMiddle => Hover;
        public override Drawing.Color MenuItemPressedGradientEnd => Hover;
    }
}
