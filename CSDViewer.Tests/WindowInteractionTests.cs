using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace CSDViewer.Tests;

public class WindowInteractionTests
{
    [Fact]
    public Task DoubleClickingThePageViewport_MaximizesAndRestoresWindowBounds() => RunWithWindow(window =>
    {
        window.UpdateLayout();
        var originalBounds = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
        var canvas = (UIElement)window.FindName("PageCanvas");

        Assert.False(RaiseMouseDown(canvas, MouseButton.Left, 1).Handled);
        Assert.False(RaiseMouseDown(canvas, MouseButton.Right, 2).Handled);
        Assert.Equal(WindowState.Normal, window.WindowState);

        Assert.True(RaiseMouseDown(canvas, MouseButton.Left, 2).Handled);
        Assert.Equal(WindowState.Maximized, window.WindowState);

        Assert.True(RaiseMouseDown(canvas, MouseButton.Left, 2).Handled);
        window.UpdateLayout();
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.Equal(originalBounds, new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ThumbnailList_CanCloseTheWindow(bool useMiddleButton) => RunWithWindow(window =>
    {
        // DocuWorksのインストールに依存せず、一覧からウィンドウへの入力の伝達を検証する。
        ((UIElement)window.FindName("PageCanvas")).Visibility = Visibility.Hidden;
        ((UIElement)window.FindName("PageThumbnailPanel")).Visibility = Visibility.Visible;
        var list = (UIElement)window.FindName("PageThumbnailList");

        Assert.False(RaiseMouseDown(list, MouseButton.Left, 2).Handled);
        Assert.Equal(WindowState.Normal, window.WindowState);

        if (useMiddleButton)
        {
            Assert.True(RaiseMouseDown(list, MouseButton.Middle, 1).Handled);
        }
        else
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(list),
                Environment.TickCount, ViewerSettings.CloseShortcutKey) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            list.RaiseEvent(args);
            Assert.True(args.Handled);
        }

        Assert.False(window.IsVisible);
    });

    private static Task RunWithWindow(Action<MainWindow> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var window = new MainWindow { ShowActivated = false };
                try
                {
                    window.Show();
                    test(window);
                }
                finally
                {
                    if (window.IsVisible)
                        window.Close();
                }

                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        }) { IsBackground = true };

        // WPFのウィンドウとマウスイベントはSTAスレッドで扱う。
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static MouseButtonEventArgs RaiseMouseDown(UIElement target, MouseButton button, int clickCount)
    {
        var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button)
        {
            RoutedEvent = Mouse.PreviewMouseDownEvent
        };
        // 実際の入力時にWPFが設定するクリック回数を再現する。
        typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(args, clickCount);
        target.RaiseEvent(args);
        return args;
    }
}
