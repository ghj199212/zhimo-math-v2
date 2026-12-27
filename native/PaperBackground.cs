using System.Windows;
using System.Windows.Media;

namespace ZhimoMath;

/// <summary>页面纸纹背景：空白 / 横线 / 网格 / 点阵。用 OnRender 绘制，不占子元素。</summary>
public sealed class PaperBackground : FrameworkElement
{
    public static readonly DependencyProperty PaperProperty =
        DependencyProperty.Register(nameof(Paper), typeof(string), typeof(PaperBackground),
            new FrameworkPropertyMetadata("grid",
                FrameworkPropertyMetadataOptions.AffectsRender));

    public string Paper
    {
        get => (string)GetValue(PaperProperty);
        set => SetValue(PaperProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));

        var linePen = new Pen(new SolidColorBrush(Color.FromRgb(0xD8, 0xE1, 0xEE)), 1);
        linePen.Freeze();
        const double step = 40;

        switch (Paper)
        {
            case "ruled":
                for (double y = step; y < h; y += step)
                    dc.DrawLine(linePen, new Point(0, y), new Point(w, y));
                break;
            case "grid":
                for (double x = step; x < w; x += step)
                    dc.DrawLine(linePen, new Point(x, 0), new Point(x, h));
                for (double y = step; y < h; y += step)
                    dc.DrawLine(linePen, new Point(0, y), new Point(w, y));
                break;
            case "dots":
            {
                var dotBrush = new SolidColorBrush(Color.FromRgb(0xB9, 0xC6, 0xD8));
                dotBrush.Freeze();
                for (double x = step; x < w; x += step)
                    for (double y = step; y < h; y += step)
                        dc.DrawEllipse(dotBrush, null, new Point(x, y), 1.6, 1.6);
                break;
            }
            // plain: 纯白
        }
    }
}
