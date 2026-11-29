using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CSDViewer.DocuWorks;
using CSDViewer.Ocr;

namespace CSDViewer;

public partial class MainWindow
{
    private DocuWorksSearchResults? searchResults;
    private DocuWorksOcrIndex? ocrIndex;
    private bool searchUsesTesseract;
    private int selectedSearchHit = -1;
    private CancellationTokenSource? searchCancellation;

    private bool CanSearch => SearchTextBox.IsEnabled && !string.IsNullOrWhiteSpace(SearchTextBox.Text);

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (searchResults is not null)
        {
            ClearSearchResults();
            UpdateStatus(documentPath ?? ViewerSettings.OpenDocumentHint);
        }
        UpdateSearchControls();
    }

    private void UpdateSearchControls()
    {
        SearchTextBox.IsEnabled = documentPath is not null && spreadController.CanInteract(this);
        SearchPreviousButton.IsEnabled = SearchNextButton.IsEnabled = CanSearch;
    }

    private async void SearchPreviousButton_Click(object sender, RoutedEventArgs e) =>
        await SearchAsync(-1, Keyboard.Modifiers == ModifierKeys.Control);

    private async void SearchNextButton_Click(object sender, RoutedEventArgs e) =>
        await SearchAsync(1, Keyboard.Modifiers == ModifierKeys.Control);

    private async Task SearchAsync(int step, bool useTesseract)
    {
        if (!CanSearch)
            return;

        if (searchUsesTesseract != useTesseract)
        {
            ClearSearchResults();
            searchUsesTesseract = useTesseract;
        }

        string text = SearchTextBox.Text.Trim();
        bool searchingThumbnails = IsShowingPageThumbnails;
        int startPage = SelectedPageNumber;
        using var cancellation = new CancellationTokenSource();
        searchCancellation = cancellation;
        if (searchingThumbnails)
            PageThumbnailList.Focus();
        else
            PageCanvas.Focus();
        StopPanning();
        string status = string.Empty;
        try
        {
            string progress = useTesseract ? "Tesseract検索を準備しています…" : "文書を検索しています…";
            string failure = useTesseract ? "Tesseractで検索できませんでした。" : "文書を検索できませんでした。";
            string resultLabel = useTesseract ? "Tesseract検索結果" : "検索結果";
            bool completed = await RunDocumentOperationAsync(progress, failure, async () =>
            {
                if (searchResults is null)
                {
                    var newResults = useTesseract
                        ? await SearchWithTesseractAsync(text, cancellation)
                        : await session.SearchAsync(text, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    searchResults = newResults;
                    UpdateThumbnailSearchHighlights();
                }

                var results = searchResults;
                int index = results.GetNextIndex(startPage, selectedSearchHit, step);
                if (index < 0)
                {
                    status = useTesseract ? "Tesseract検索結果 0件。検索文字列が見つかりませんでした。"
                        : "検索文字列が見つかりませんでした。";
                }
                else
                {
                    DocuWorksSearchHit hit = results.Hits[index];
                    if (searchingThumbnails)
                        SelectPageThumbnail(hit.Page);
                    else if (hit.Page != currentPage)
                        await DisplayPageAsync(hit.Page);

                    selectedSearchHit = index;
                    Rect bounds = UpdateSearchHighlight();
                    status = $"{resultLabel} {index + 1} / {results.Hits.Count}";
                    if (!searchingThumbnails)
                    {
                        if (bounds.IsEmpty)
                            status += "（このページの文字位置は取得できません）";
                        else if (viewport.Reveal(bounds))
                            ApplyPageTransform();
                    }
                }

                if (results.UnsearchablePages > 0)
                    status += $" 検索できないページが{results.UnsearchablePages}件あります。";
            }, cancellation.Token);

            if (completed && !isClosed)
            {
                UpdateStatus(status);
                if (!searchingThumbnails)
                    spreadController.ScheduleView(this);
            }
        }
        finally
        {
            searchCancellation = null;
        }
    }

    private async Task<DocuWorksSearchResults> SearchWithTesseractAsync(string text, CancellationTokenSource cancellation)
    {
        if (ocrIndex is null)
        {
            var progress = new Progress<int>(prepared =>
            {
                if (searchCancellation != cancellation || !isBusy || cancellation.IsCancellationRequested)
                    return;

                bool recognizing = prepared == pageCount;
                DocumentProgressBar.Maximum = pageCount;
                DocumentProgressBar.Value = prepared;
                DocumentProgressBar.IsIndeterminate = recognizing;
                UpdateStatus(recognizing ? "Tesseractで文字を認識しています…"
                    : $"Tesseract用のページ画像を準備しています… ({prepared} / {pageCount})");
            });
            ocrIndex = await session.RecognizePagesAsync(pageCount, cancellation.Token, progress);
        }

        var index = ocrIndex;
        return await Task.Run(() => index.Search(text, cancellation.Token), cancellation.Token);
    }

    private void ClearSearchResults()
    {
        searchResults = null;
        selectedSearchHit = -1;
        SearchHighlight.Data = null;
        UpdateThumbnailSearchHighlights();
    }

    private Rect UpdateSearchHighlight()
    {
        if (searchResults is null || selectedSearchHit < 0 || searchResults.Hits[selectedSearchHit].Page != currentPage)
        {
            SearchHighlight.Data = null;
            return Rect.Empty;
        }

        // 画像と同じページ座標を使い、拡大縮小や回転は画像の変換を共有する。
        var geometry = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (Rect rect in searchResults.Hits[selectedSearchHit].GetHighlightRectangles(viewport.PageBounds))
            geometry.Children.Add(new RectangleGeometry(rect));

        geometry.Freeze();
        SearchHighlight.Data = geometry;
        return geometry.Bounds;
    }
}
