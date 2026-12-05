using System.Windows;
using System.Windows.Input;

namespace CSDViewer;

public partial class MainWindow
{
    private readonly SpreadController spreadController;
    private readonly Dictionary<int, int> pageRotations = [];

    internal bool IsSyncBusy => isClosed || isBusy;
    internal PageSyncState? SyncViewState => viewport.GetSyncState();
    private MainWindow? SyncPartner => spreadController.GetPartner(this);

    private void NewWindowButton_Click(object sender, RoutedEventArgs e) => CreateNewWindow();
    private void SyncButton_Click(object sender, RoutedEventArgs e) => spreadController.Toggle(this);
    private void RotateRightButton_Click(object sender, RoutedEventArgs e) => spreadController.Rotate(this, 1);
    private void RotateLeftButton_Click(object sender, RoutedEventArgs e) => spreadController.Rotate(this, -1);

    private void CreateNewWindow()
    {
        if (Application.Current is App app)
            app.OpenWindow(near: this);
    }

    internal void SetSyncEnabled(bool enabled)
    {
        SyncButton.IsChecked = enabled;
        UpdateSyncControls();
    }

    internal void UpdateSyncStatus(string message) => UpdateStatus(message);

    internal void UpdateSyncControls()
    {
        bool canInteract = spreadController.CanInteract(this);
        PageThumbnailButton.IsEnabled = CanTogglePageThumbnails;
        SaveDocumentButton.IsEnabled = canInteract && documentPath is not null;
        CropSaveDestinationButton.IsEnabled = canInteract;
        SyncButton.IsEnabled = canInteract;
        RotateLeftButton.IsEnabled = RotateRightButton.IsEnabled = canInteract && !IsShowingPageThumbnails
            && (fittedPage is not null || SyncPartner?.fittedPage is not null);
        UpdateSearchControls();
        UpdatePanAvailability();
        CommandManager.InvalidateRequerySuggested();
    }

    internal Task NavigateLocallyAsync(int step, bool moveFile, PageTurnOptions pageTurn) => moveFile
        ? GoToFileLocallyAsync(step) : GoToPageLocallyAsync(currentPage + step, pageTurn);

    internal void ApplySyncView(PageSyncState state)
    {
        double previousScale = viewport.Scale;
        bool wasFit = viewport.IsFit;
        CancelCropDrag();
        if (!viewport.ApplySyncState(state))
            return;

        if (viewport.IsFit != wasFit || Math.Abs(viewport.Scale - previousScale) > previousScale * ViewerSettings.SyncZoomToleranceRatio)
            RefreshPageView();
        else
            ApplyPageTransform();
    }

    internal void RotatePageLocally(int step)
    {
        if (IsShowingPageThumbnails || fittedPage is null)
            return;

        StopPanning();
        ClearCropSelection();
        Size previousSize = viewport.DisplayPageSize;
        viewport.SetRotation(viewport.Rotation + step);
        // ページを行き来しても現在の文書の回転を保持する。
        if (viewport.Rotation == 0)
            pageRotations.Remove(currentPage);
        else
            pageRotations[currentPage] = viewport.Rotation;

        ResizeWindowForPageOrientation(previousSize, viewport.DisplayPageSize);
        RefreshPageView();
    }
}
