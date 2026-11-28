using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace CSDViewer.Tests;

public class WindowInteractionTests
{
    [Fact]
    public Task DoubleClickingThePageViewport_MaximizesAndRestoresWindowBounds()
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
                }
                finally
                {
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
