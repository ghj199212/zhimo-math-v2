using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ZhimoMath;

/// <summary>
/// 截图插入：Win32 BitBlt 抓全屏（虚拟屏幕），全屏覆盖层框选区域，
/// 返回裁剪后的 BitmapSource。零第三方依赖。
/// </summary>
public static class Screenshot
{
    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h,
        IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    private const uint Srccopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;

    /// <summary>抓取虚拟屏幕，返回位图与虚拟屏幕左上角（物理像素）。</summary>
    public static BitmapSource CaptureScreen(out int originX, out int originY)
    {
        originX = (int)SystemParameters.VirtualScreenLeft;
        originY = (int)SystemParameters.VirtualScreenTop;
        int w = (int)SystemParameters.VirtualScreenWidth;
        int h = (int)SystemParameters.VirtualScreenHeight;
        // VirtualScreen* 是 WPF 逻辑单位；用 DPI 换算物理像素
        double dpiScale = 1;
        if (Application.Current.MainWindow != null)
        {
            var src = PresentationSource.FromVisual(Application.Current.MainWindow);
            if (src?.CompositionTarget != null)
                dpiScale = src.CompositionTarget.TransformToDevice.M11;
        }
        int pw = (int)Math.Round(w * dpiScale);
        int ph = (int)Math.Round(h * dpiScale);
        int px = (int)Math.Round(originX * dpiScale);
        int py = (int)Math.Round(originY * dpiScale);
        originX = px; originY = py;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr bmp = CreateCompatibleBitmap(screenDc, pw, ph);
        IntPtr old = SelectObject(memDc, bmp);
        BitBlt(memDc, 0, 0, pw, ph, screenDc, px, py, Srccopy | CaptureBlt);
        SelectObject(memDc, old);
        BitmapSource result;
        try
        {
            result = Imaging.CreateBitmapSourceFromHBitmap(
                bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            result.Freeze();
        }
        finally
        {
            DeleteObject(bmp);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
        return result;
    }

    public enum Choice { Cancel, CurrentPage, NewPage, Clipboard }
    public sealed record Selection(BitmapSource Image, Choice Where);

    /// <summary>显示框选覆盖层；用户拖选后点按钮或按快捷键，Esc 取消。</summary>
    public static Selection? PickRegion(Window owner, BitmapSource shot)
    {
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
            Cursor = Cursors.Cross,
            Background = Brushes.Black,
            Owner = owner,
        };
        // 覆盖虚拟屏幕（逻辑单位）
        win.Left = SystemParameters.VirtualScreenLeft;
        win.Top = SystemParameters.VirtualScreenTop;
        win.Width = SystemParameters.VirtualScreenWidth;
        win.Height = SystemParameters.VirtualScreenHeight;

        var root = new Grid();
        var img = new Image { Source = shot, Stretch = Stretch.Fill };
        root.Children.Add(img);
        var dim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(110, 10, 16, 30)) };
        root.Children.Add(dim);
        var canvas = new Canvas();
        root.Children.Add(canvas);
        var selRect = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0x24, 0x64, 0xE9)),
            StrokeThickness = 2,
            Fill = new SolidColorBrush(Color.FromArgb(40, 0x24, 0x64, 0xE9)),
            Visibility = Visibility.Collapsed,
        };
        canvas.Children.Add(selRect);
        var hint = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 9, 16, 9),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 22, 0, 0),
            Child = new TextBlock
            {
                Text = "拖动框选截图区域，松手后选择插入位置（Esc 取消）",
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromRgb(0x1C, 0x24, 0x36)),
            },
        };
        root.Children.Add(hint);

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 26),
            Visibility = Visibility.Collapsed,
        };
        var barBorder = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 6, 8, 6),
            Child = bar,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 20),
            Visibility = Visibility.Collapsed,
        };
        root.Children.Add(barBorder);
        win.Content = root;

        Point start = new();
        Rect selection = Rect.Empty;
        bool dragging = false;
        Selection? result = null;

        BitmapSource Crop()
        {
            double sx = shot.PixelWidth / win.Width;
            double sy = shot.PixelHeight / win.Height;
            var rect = new Int32Rect(
                Math.Clamp((int)(selection.X * sx), 0, shot.PixelWidth - 1),
                Math.Clamp((int)(selection.Y * sy), 0, shot.PixelHeight - 1),
                Math.Max(1, (int)(selection.Width * sx)),
                Math.Max(1, (int)(selection.Height * sy)));
            if (rect.X + rect.Width > shot.PixelWidth) rect.Width = shot.PixelWidth - rect.X;
            if (rect.Y + rect.Height > shot.PixelHeight) rect.Height = shot.PixelHeight - rect.Y;
            var cropped = new CroppedBitmap(shot, rect);
            cropped.Freeze();
            return cropped;
        }

        void Finish(Choice where)
        {
            if (where != Choice.Cancel && selection.Width >= 8 && selection.Height >= 8)
                result = new Selection(Crop(), where);
            win.Close();
        }

        foreach (var (label, where) in new[]
        {
            ("插入本页", Choice.CurrentPage),
            ("插入新页", Choice.NewPage),
            ("复制到剪贴板", Choice.Clipboard),
            ("取消", Choice.Cancel),
        })
        {
            var btn = new Button
            {
                Content = label,
                Height = 38,
                Padding = new Thickness(16, 0, 16, 0),
                Margin = new Thickness(4, 0, 4, 0),
                FontSize = 13,
                Cursor = Cursors.Hand,
            };
            var captured = where;
            btn.Click += (_, _) => Finish(captured);
            bar.Children.Add(btn);
        }

        win.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is Button) return;
            start = e.GetPosition(root);
            dragging = true;
            selection = new Rect(start, start);
            selRect.Visibility = Visibility.Visible;
            barBorder.Visibility = Visibility.Collapsed;
            win.CaptureMouse();
        };
        win.MouseMove += (_, e) =>
        {
            if (!dragging) return;
            var pos = e.GetPosition(root);
            selection = new Rect(
                Math.Min(start.X, pos.X), Math.Min(start.Y, pos.Y),
                Math.Abs(pos.X - start.X), Math.Abs(pos.Y - start.Y));
            Canvas.SetLeft(selRect, selection.X);
            Canvas.SetTop(selRect, selection.Y);
            selRect.Width = selection.Width;
            selRect.Height = selection.Height;
        };
        win.MouseLeftButtonUp += (_, _) =>
        {
            if (!dragging) return;
            dragging = false;
            win.ReleaseMouseCapture();
            if (selection.Width >= 8 && selection.Height >= 8)
            {
                bar.Visibility = Visibility.Visible;
                barBorder.Visibility = Visibility.Visible;
                hint.Visibility = Visibility.Collapsed;
            }
        };
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Finish(Choice.Cancel);
            else if (e.Key == Key.Enter) Finish(Choice.CurrentPage);
        };
        win.ShowDialog();
        return result;
    }
}
