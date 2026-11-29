using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace CSDViewer;

public partial class MainWindow
{
    private PageThumbnail[]? pageThumbnails;
    private CancellationTokenSource? thumbnailRequest;

    private bool IsShowingPageThumbnails => PageThumbnailPanel?.Visibility == Visibility.Visible;
    private bool CanTogglePageThumbnails => !isClosed && !isBusy && pageCount >= ViewerSettings.FirstPage;
    private int SelectedPageNumber => IsShowingPageThumbnails && PageThumbnailList.SelectedItem is PageThumbnail thumbnail
        ? thumbnail.Page : currentPage;

    private void PageThumbnailButton_Click(object sender, RoutedEventArgs e) => TogglePageThumbnails();

    private void TogglePageThumbnails()
    {
        if (!CanTogglePageThumbnails)
            return;

        if (IsShowingPageThumbnails)
        {
            HidePageThumbnails();
            ScheduleDetailRender();
        }
        else
        {
            StopPanning();
            CancelCropDrag();
            CancelDetailRender();
            if (pageThumbnails is null)
            {
                pageThumbnails = Enumerable.Range(ViewerSettings.FirstPage, pageCount)
                    .Select(page => new PageThumbnail(page)).ToArray();
                UpdateThumbnailSearchHighlights();
                PageThumbnailList.ItemsSource = pageThumbnails;
            }
            // 一覧の選択と表示中のページを分け、切り替え前の倍率や位置を保つ。
            PageCanvas.Visibility = Visibility.Hidden;
            PageThumbnailPanel.Visibility = Visibility.Visible;
            PageThumbnailButton.IsChecked = true;
            SelectPageThumbnail(currentPage);
            PageThumbnailList.Focus();
            StartThumbnailLoad();
        }

        spreadController.RefreshControls(this);
    }

    private void SelectPageThumbnail(int page)
    {
        PageThumbnailList.SelectedIndex = page - ViewerSettings.FirstPage;
        PageThumbnailList.ScrollIntoView(PageThumbnailList.SelectedItem);
    }

    private void HidePageThumbnails()
    {
        if (!IsShowingPageThumbnails)
            return;

        CancelThumbnailLoad();
        PageThumbnailButton.IsChecked = false;
        PageThumbnailPanel.Visibility = Visibility.Collapsed;
        PageCanvas.Visibility = Visibility.Visible;
        PageCanvas.Focus();
    }

    private void ClearPageThumbnails()
    {
        HidePageThumbnails();
        PageThumbnailList.ItemsSource = null;
        pageThumbnails = null;
    }

    private void UpdateThumbnailSearchHighlights()
    {
        if (pageThumbnails is null)
            return;

        var matchedPages = searchResults?.Hits.Select(hit => hit.Page).ToHashSet();
        foreach (var thumbnail in pageThumbnails)
            thumbnail.SetSearchHit(matchedPages?.Contains(thumbnail.Page) == true);
    }

    private async void PageThumbnailList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || !CanTogglePageThumbnails || e.OriginalSource is not DependencyObject hit
            || ItemsControl.ContainerFromElement(PageThumbnailList, hit) is not ListBoxItem { DataContext: PageThumbnail item })
            return;

        e.Handled = true;
        if (item.Page == currentPage)
            TogglePageThumbnails();
        else
            await GoToPageLocallyAsync(item.Page);
    }

    private void StartThumbnailLoad()
    {
        if (IsShowingPageThumbnails && !isBusy && !isClosed && thumbnailRequest is null && pageThumbnails is { } items)
            _ = LoadThumbnailsAsync(items);
    }

    private void CancelThumbnailLoad()
    {
        thumbnailRequest?.Cancel();
        thumbnailRequest = null;
    }

    private async Task LoadThumbnailsAsync(PageThumbnail[] items)
    {
        using var request = new CancellationTokenSource();
        thumbnailRequest = request;
        int failed = items.Count(item => item.IsUnavailable);
        int completed = failed + items.Count(item => item.Image is not null);
        int startIndex = PageThumbnailList.SelectedIndex;
        try
        {
            // 選択ページから読み始め、ページごとに待機して操作を受け付ける。
            for (int offset = 0; offset < items.Length; offset++)
            {
                var item = items[(Math.Max(0, startIndex) + offset) % items.Length];
                if (item.Image is not null || item.IsUnavailable)
                    continue;

                SetThumbnailStatus($"サムネイルを読み込んでいます… {completed} / {items.Length}");
                try
                {
                    var image = await session.ReadThumbnailAsync(item.Page, request.Token);
                    request.Token.ThrowIfCancellationRequested();
                    item.SetImage(image);
                }
                catch (Exception error) when (IsDocumentOperationError(error) || error is NotSupportedException)
                {
                    request.Token.ThrowIfCancellationRequested();
                    item.IsUnavailable = true;
                    failed++;
                    Trace.TraceWarning("{0}ページ目のサムネイルを読み込めませんでした。{1}", item.Page, error.Message);
                }
                completed++;
            }

            SetThumbnailStatus(failed == 0 ? null : $"{failed}ページのサムネイルを表示できませんでした。");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // 一覧を閉じたり別の操作を始めたりした場合、読み込み済みの画像だけを保持する。
        }
        catch (Exception error) when (IsDocuWorksApiUnavailable(error))
        {
            if (!request.IsCancellationRequested)
                SetThumbnailStatus("サムネイル取得に対応するDocuWorks APIが見つかりません。");
        }
        finally
        {
            if (thumbnailRequest == request)
                thumbnailRequest = null;
        }
    }

    private void SetThumbnailStatus(string? message)
    {
        PageThumbnailStatus.Text = message ?? string.Empty;
        PageThumbnailStatus.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed class PageThumbnail(int page) : INotifyPropertyChanged
    {
        public int Page { get; } = page;
        public BitmapSource? Image { get; private set; }
        public bool HasSearchHit { get; private set; }
        internal bool IsUnavailable { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        internal void SetImage(BitmapSource image)
        {
            Image = image;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        }

        internal void SetSearchHit(bool hasSearchHit)
        {
            if (HasSearchHit == hasSearchHit)
                return;

            HasSearchHit = hasSearchHit;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasSearchHit)));
        }
    }
}
