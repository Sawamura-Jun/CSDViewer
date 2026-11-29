using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CSDViewer;

public partial class MainWindow
{
    private readonly PageCropSelection cropSelection = new();
    private readonly List<Rectangle> cropHandles = [];
    private string? cropSaveDestination;
    private CancellationTokenSource? cropCancellation;

    private bool CanEditCrop => fittedPage is not null && spreadController.CanInteract(this);
    private string CropSaveDestination => cropSaveDestination ??= PageCropPng.DefaultDestination;

    private void InitializeCropOverlay()
    {
        for (int index = 0; index < 8; index++)
        {
            var handle = new Rectangle
            {
                Width = ViewerSettings.CropHandleSize, Height = ViewerSettings.CropHandleSize,
                Fill = Brushes.Black, Stroke = CropRubberBand.Stroke, StrokeThickness = 1
            };
            cropHandles.Add(handle);
            CropSelectionOverlay.Children.Add(handle);
        }
    }

    private void CropSaveDestinationButton_Click(object sender, RoutedEventArgs e)
    {
        if (!spreadController.CanInteract(this))
            return;

        CancelCropDrag();
        var dialog = new CropSaveDestinationWindow(this, CropSaveDestination);
        if (dialog.ShowDialog() == true)
            cropSaveDestination = dialog.Destination;
    }

    private void PageCanvas_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!CanEditCrop || cropSelection.IsDragging)
            return;

        StopPanning();
        if (cropSelection.BeginSelection(e.GetPosition(PageCanvas), viewport))
            e.Handled = CaptureCropDrag();
    }

    private void PageCanvas_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (cropSelection.Mode != CropHit.NewSelection)
            return;

        e.Handled = true;
        CompleteCropDrag(e.GetPosition(PageCanvas));
    }

    private bool CaptureCropDrag()
    {
        // キャプチャ中は、ポインターが表示領域を出てもドラッグとボタンの解放を受け取る。
        if (!PageCanvas.CaptureMouse())
        {
            CancelCropDrag();
            return false;
        }

        PageCanvas.Focus();
        UpdatePanCursor();
        return true;
    }

    private bool CompleteCropDrag(Point position)
    {
        bool save = cropSelection.End(position, viewport);
        ReleaseCropCapture();
        return save;
    }

    private void CancelCropDrag()
    {
        if (!cropSelection.IsDragging)
            return;

        cropSelection.CancelDrag();
        ReleaseCropCapture();
    }

    private void ClearCropSelection()
    {
        if (!cropSelection.HasSelection && !cropSelection.IsDragging)
            return;

        bool release = cropSelection.IsDragging;
        cropSelection.Clear();
        if (release)
            ReleaseCropCapture();
        else
        {
            UpdateCropOverlay();
            UpdatePanCursor();
        }
    }

    private void ReleaseCropCapture()
    {
        if (PageCanvas.IsMouseCaptured)
            PageCanvas.ReleaseMouseCapture();

        UpdateCropOverlay();
        UpdatePanCursor();
    }

    private void UpdateCropOverlay()
    {
        CropSelectionOverlay.Visibility = cropSelection.HasSelection ? Visibility.Visible : Visibility.Collapsed;
        if (!cropSelection.HasSelection)
            return;

        Rect bounds = viewport.GetViewBounds(cropSelection.Rectangle);
        Canvas.SetLeft(CropRubberBand, bounds.Left);
        Canvas.SetTop(CropRubberBand, bounds.Top);
        CropRubberBand.Width = bounds.Width;
        CropRubberBand.Height = bounds.Height;

        double centerX = bounds.Left + bounds.Width / 2;
        double centerY = bounds.Top + bounds.Height / 2;
        Point[] positions = [bounds.TopLeft, new(centerX, bounds.Top), bounds.TopRight,
            new(bounds.Right, centerY), bounds.BottomRight, new(centerX, bounds.Bottom),
            bounds.BottomLeft, new(bounds.Left, centerY)];
        for (int index = 0; index < cropHandles.Count; index++)
        {
            Canvas.SetLeft(cropHandles[index], positions[index].X - ViewerSettings.CropHandleSize / 2);
            Canvas.SetTop(cropHandles[index], positions[index].Y - ViewerSettings.CropHandleSize / 2);
        }
    }

    private Cursor? GetCropCursor(Point position)
    {
        if (!CanEditCrop || panPointer is not null)
            return null;

        CropHit hit = cropSelection.IsDragging ? cropSelection.Mode : cropSelection.HitTest(position, viewport);
        return hit switch
        {
            CropHit.NewSelection => Cursors.Cross,
            CropHit.Left | CropHit.Top or CropHit.Right | CropHit.Bottom => Cursors.SizeNWSE,
            CropHit.Right | CropHit.Top or CropHit.Left | CropHit.Bottom => Cursors.SizeNESW,
            CropHit.Left or CropHit.Right => Cursors.SizeWE,
            CropHit.Top or CropHit.Bottom => Cursors.SizeNS,
            CropHit.Inside => cropSelection.IsDragging ? Cursors.SizeAll : Cursors.Hand,
            _ => null
        };
    }

    private async Task ExportCropAsync(bool saveFile)
    {
        if (!CanEditCrop || !cropSelection.HasSelection || cropSelection.IsDragging
            || fittedPage is not { } page || documentPath is not { } source)
            return;

        StopPanning();
        Rect selection = cropSelection.Rectangle;
        int pageNumber = currentPage;
        int rotation = viewport.Rotation;
        using var cancellation = new CancellationTokenSource();
        cropCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        string? status = null;
        try
        {
            bool completed = await RunDocumentOperationAsync(
                saveFile ? "切り抜きを保存してコピーしています…" : "切り抜きをコピーしています…",
                "切り抜きを出力できませんでした。", async () =>
                {
                    string? target = null;
                    bool overwrite = false;
                    if (saveFile)
                    {
                        try
                        {
                            target = PageCropPng.ResolveDestination(source, CropSaveDestination, DateTime.Now);
                        }
                        catch (Exception error) when (error is ArgumentException or NotSupportedException)
                        {
                            throw new IOException("切り抜きの保存先が無効です。", error);
                        }

                        overwrite = File.Exists(target);
                        if (overwrite && MessageBox.Show(this,
                                $"保存先に同じ名前のPNGがあります。上書きしますか？\n\n{target}",
                                "切り抜きを保存", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
                            != MessageBoxResult.Yes)
                        {
                            status = "切り抜きの保存を中止しました。";
                            return;
                        }
                    }

                    PageCropPng png = await session.RenderCropAsync(pageNumber, page.ReferenceSize, selection, rotation, token);
                    if (target is not null)
                        await png.SaveAsync(target, overwrite, token);

                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var stream = new MemoryStream(png.Bytes, writable: false);
                        Clipboard.SetDataObject(png.CreateClipboardData(stream), copy: true);
                    }
                    catch (ExternalException error) when (target is not null)
                    {
                        status = $"PNGを保存しました。クリップボードにコピーできませんでした。{target} ({error.Message})";
                        return;
                    }
                    catch (ExternalException error)
                    {
                        throw new IOException($"クリップボードにコピーできませんでした。{error.Message}", error);
                    }

                    status = target is null ? "切り抜きをPNGでコピーしました。" : $"PNGを保存してコピーしました。{target}";
                }, token);

            if (completed && !isClosed && status is not null)
                UpdateStatus(status);
        }
        finally
        {
            cropCancellation = null;
        }
    }
}
