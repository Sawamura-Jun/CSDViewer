using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CSDViewer.DocuWorks;

namespace CSDViewer.Tests;

public class WindowInteractionTests
{
    [Theory]
    [InlineData(0.5, BitmapScalingMode.NearestNeighbor, BitmapScalingMode.NearestNeighbor)]
    [InlineData(1.5, BitmapScalingMode.HighQuality, BitmapScalingMode.LowQuality)]
    public Task PageScaling_UsesScreenPixelsToChooseInterpolation(
        double bitmapScale, BitmapScalingMode settledMode, BitmapScalingMode interactingMode) => RunWithWindow(window =>
    {
        window.UpdateLayout();
        var canvas = (FrameworkElement)window.FindName("PageCanvas");
        var image = (UIElement)window.FindName("DocumentPageImage");
        Size pageSize = canvas.RenderSize;
        DpiScale dpi = VisualTreeHelper.GetDpi(canvas);
        int width = (int)Math.Ceiling(pageSize.Width * dpi.DpiScaleX * bitmapScale);
        int height = (int)Math.Ceiling(pageSize.Height * dpi.DpiScaleY * bitmapScale);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, new byte[width * height], width);

        // SDKに依存せず、実ウィンドウのDPIで拡大と縮小の両方を検証する。
        typeof(MainWindow).GetMethod("ShowPage", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [new RenderedPage(bitmap, pageSize, ViewerSettings.ReferenceDpi), 0, false]);
        Assert.Equal(settledMode, RenderOptions.GetBitmapScalingMode(image));

        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120)
        {
            RoutedEvent = Mouse.PreviewMouseWheelEvent
        };
        canvas.RaiseEvent(wheel);
        Assert.True(wheel.Handled);
        Assert.Equal(interactingMode, RenderOptions.GetBitmapScalingMode(image));
    });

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
