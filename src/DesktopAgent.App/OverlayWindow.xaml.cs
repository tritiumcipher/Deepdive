using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DesktopAgent.Core.Interfaces;
using DesktopAgent.Core.Models;

namespace DesktopAgent.App;

public partial class OverlayWindow : Window, IOverlayGuide
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExLayered = 0x00080000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private double _cursorX;
    private double _cursorY;

    public OverlayWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        SourceInitialized += (_, _) => MakeClickThrough();
    }

    public void ShowCaption(string text)
    {
        Dispatcher.Invoke(() =>
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                CaptionBubble.Visibility = Visibility.Collapsed;
                CaptionText.Text = string.Empty;
                return;
            }

            CaptionText.Text = text;
            CaptionBubble.Visibility = Visibility.Visible;
            EnsureVisible();
        });
    }

    public void Annotate(OverlayAnnotation annotation)
    {
        Dispatcher.Invoke(() =>
        {
            EnsureVisible();
            var left = annotation.X - SystemParameters.VirtualScreenLeft;
            var top = annotation.Y - SystemParameters.VirtualScreenTop;
            var width = Math.Max(28, annotation.Width);
            var height = Math.Max(28, annotation.Height);

            if (!string.Equals(annotation.Kind, "label", StringComparison.OrdinalIgnoreCase))
            {
                var circle = new Ellipse
                {
                    Width = width + 16,
                    Height = height + 16,
                    Stroke = new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                    StrokeThickness = 3,
                    Fill = Brushes.Transparent
                };
                Canvas.SetLeft(circle, left - 8);
                Canvas.SetTop(circle, top - 8);
                AnnotationLayer.Children.Add(circle);
            }

            if (!string.IsNullOrWhiteSpace(annotation.Label) || string.Equals(annotation.Kind, "label", StringComparison.OrdinalIgnoreCase))
            {
                var label = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(230, 27, 36, 48)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(8, 4, 8, 4),
                    Child = new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(annotation.Label) ? "Look here" : annotation.Label,
                        Foreground = Brushes.White,
                        FontSize = 13
                    }
                };
                Canvas.SetLeft(label, left);
                Canvas.SetTop(label, Math.Max(0, top - 28));
                AnnotationLayer.Children.Add(label);
            }
        });
    }

    public void ClearAnnotations()
    {
        Dispatcher.Invoke(() =>
        {
            AnnotationLayer.Children.Clear();
            ReviewBanner.Visibility = Visibility.Collapsed;
        });
    }

    public void ShowReview(string message)
    {
        Dispatcher.Invoke(() =>
        {
            ReviewText.Text = message;
            ReviewBanner.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
            EnsureVisible();
        });
    }

    public Task ShowCursorAsync()
    {
        return Dispatcher.InvokeAsync(() =>
        {
            EnsureVisible();
            AgentCursor.Visibility = Visibility.Visible;
        }).Task;
    }

    public Task HideCursorAsync()
    {
        return Dispatcher.InvokeAsync(() => AgentCursor.Visibility = Visibility.Collapsed).Task;
    }

    public Task MoveCursorAsync(int screenX, int screenY, int durationMs, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.Invoke(() =>
        {
            EnsureVisible();
            AgentCursor.Visibility = Visibility.Visible;
            var targetX = screenX - SystemParameters.VirtualScreenLeft - 6;
            var targetY = screenY - SystemParameters.VirtualScreenTop - 4;
            if (durationMs <= 0)
            {
                PlaceCursor(targetX, targetY);
                tcs.TrySetResult();
                return;
            }

            var xAnim = new DoubleAnimation(_cursorX, targetX, TimeSpan.FromMilliseconds(durationMs))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            var yAnim = new DoubleAnimation(_cursorY, targetY, TimeSpan.FromMilliseconds(durationMs))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
            };
            yAnim.Completed += (_, _) =>
            {
                PlaceCursor(targetX, targetY);
                tcs.TrySetResult();
            };
            AgentCursor.BeginAnimation(Canvas.LeftProperty, xAnim);
            AgentCursor.BeginAnimation(Canvas.TopProperty, yAnim);
        });

        cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        return tcs.Task;
    }

    public Task PulseClickAsync()
    {
        return Dispatcher.InvokeAsync(() =>
        {
            var pulse = new DoubleAnimation(28, 36, TimeSpan.FromMilliseconds(90))
            {
                AutoReverse = true
            };
            CursorHalo.BeginAnimation(WidthProperty, pulse);
            CursorHalo.BeginAnimation(HeightProperty, pulse);
        }).Task;
    }

    private void PlaceCursor(double x, double y)
    {
        AgentCursor.BeginAnimation(Canvas.LeftProperty, null);
        AgentCursor.BeginAnimation(Canvas.TopProperty, null);
        Canvas.SetLeft(AgentCursor, x);
        Canvas.SetTop(AgentCursor, y);
        _cursorX = x;
        _cursorY = y;
    }

    private void EnsureVisible()
    {
        if (!IsVisible)
        {
            Show();
        }
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, style | WsExTransparent | WsExLayered | WsExToolWindow | WsExNoActivate);
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
