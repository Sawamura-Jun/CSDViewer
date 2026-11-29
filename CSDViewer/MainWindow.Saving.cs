using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace CSDViewer;

public partial class MainWindow
{
    private CancellationTokenSource? saveCancellation;

    private async void SaveDocumentButton_Click(object sender, RoutedEventArgs e) =>
        await SaveCurrentFileAsync(chooseDestination: (Keyboard.Modifiers & ModifierKeys.Control) != 0);

    private async Task SaveCurrentFileAsync(bool chooseDestination)
    {
        if (!spreadController.CanInteract(this) || documentPath is not { } source)
            return;

        IInputElement? previousFocus = IsKeyboardFocusWithin ? Keyboard.FocusedElement : null;
        using var cancellation = new CancellationTokenSource();
        saveCancellation = cancellation;
        StopPanning();
        BeginDocumentOperation("文書を保存しています…");
        string? target = null;
        try
        {
            string desktop = DesktopFileSave.DefaultDirectory;
            target = chooseDestination ? ChooseSaveDestination(source, desktop) : Path.Combine(desktop, Path.GetFileName(source));
            cancellation.Token.ThrowIfCancellationRequested();
            if (target is null)
            {
                UpdateStatus("保存を中止しました。");
                return;
            }

            bool overwrite = File.Exists(target);
            if (overwrite && MessageBox.Show(this,
                    $"保存先に同じ名前のファイルがあります。上書きしますか？\n\n{target}",
                    "文書を保存", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                UpdateStatus("保存を中止しました。");
                return;
            }

            string saved = await DesktopFileSave.CopyAsync(source, target, overwrite, cancellation.Token);
            UpdateStatus($"文書を保存しました。{saved}");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            UpdateStatus("保存を中止しました。");
        }
        catch (Exception error) when (IsDocumentOperationError(error) || error is ArgumentException or NotSupportedException)
        {
            UpdateStatus($"文書を保存できませんでした。{error.Message}");
            if (!closeWhenReady)
                MessageBox.Show(this, $"文書を保存できませんでした。\n\n元の文書：{source}\n保存先：{target}\n\n{error.Message}",
                    "保存エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            saveCancellation = null;
            EndDocumentOperation();

            // 保存中にボタンを無効にして外れたフォーカスを、操作可能になってから戻す。
            if (!isClosed && IsActive && !IsKeyboardFocusWithin)
            {
                if (previousFocus is not null)
                    Keyboard.Focus(previousFocus);
                if (!IsKeyboardFocusWithin)
                    Keyboard.Focus(this);
            }
        }
    }

    private string? ChooseSaveDestination(string source, string desktop)
    {
        string extension = Path.GetExtension(source);
        var dialog = new SaveFileDialog
        {
            Title = "名前を付けて保存",
            InitialDirectory = desktop,
            FileName = Path.GetFileName(source),
            DefaultExt = extension,
            Filter = $"DocuWorksファイル (*{extension})|*{extension}",
            RestoreDirectory = true,
            // 通常の保存と同じ上書き確認を使う。
            OverwritePrompt = false
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
}
