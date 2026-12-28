using System.Windows;
using System.Windows.Media;

namespace ZhimoMath;

/// <summary>页面纸纹背景：空白 / 横线 / 网格 / 点阵，背景色与间距可调。用 OnRender 绘制。</summary>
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

    public static readonly DependencyProperty BgColorProperty =
        DependencyProperty.Register(nameof(BgColor), typeof(Color), typeof(PaperBackground),
            new FrameworkPropertyMetadata(Colors.White,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public Color BgColor
    {
        get => (Color)GetValue(BgColorProperty);
        set => SetValue(BgColorProperty, value);
    }

    public static readonly DependencyProperty SpacingProperty =
        DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(PaperBackground),
            new FrameworkPropertyMetadata(40.0,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var bg = new SolidColorBrush(BgColor);
        bg.Freeze();
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));

        // 深色背景上纸纹用浅色，浅色背景用蓝灰
        double lum = 0.299 * BgColor.R + 0.587 * BgColor.G + 0.114 * BgColor.B;
        var lineColor = lum < 110
            ? Color.FromArgb(90, 255, 255, 255)
            : Color.FromRgb(0xD8, 0xE1, 0xEE);
        var linePen = new Pen(new SolidColorBrush(lineColor), 1);
        linePen.Freeze();
        double step = Spacing is >= 16 and <= 120 ? Spacing : 40;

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
                var dotBrush = new SolidColorBrush(
                    lum < 110 ? Color.FromArgb(140, 255, 255, 255)
                              : Color.FromRgb(0xB9, 0xC6, 0xD8));
                dotBrush.Freeze();
                for (double x = step; x < w; x += step)
                    for (double y = step; y < h; y += step)
                        dc.DrawEllipse(dotBrush, null, new Point(x, y), 1.6, 1.6);
                break;
            }
            // plain: 纯背景色
        }
    }
}
