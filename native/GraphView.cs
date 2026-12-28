using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ZhimoMath;

/// <summary>
/// 函数图像元素视图：坐标系（网格/刻度/箭头）+ 曲线 + 零点标注。
/// 用 OnRender 绘制，元素数据在 ElementData（Expr/XMin/XMax/YMin/YMax/ShowRoots/Color）。
/// </summary>
public sealed class GraphView : FrameworkElement
{
    public ElementData Data { get; }

    public GraphView(ElementData data)
    {
        Data = data;
        ClipToBounds = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 10 || h <= 10) return;
        var d = Data;
        double xMin = d.XMin, xMax = d.XMax, yMin = d.YMin, yMax = d.YMax;
        if (xMax <= xMin) { xMin = -6; xMax = 6; }
        if (yMax <= yMin) { yMin = -4; yMax = 4; }

        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
        var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(0xC9, 0xD4, 0xE6)), 1);
        borderPen.Freeze();
        dc.DrawRectangle(null, borderPen, new Rect(0.5, 0.5, w - 1, h - 1));

        double MapX(double x) => (x - xMin) / (xMax - xMin) * w;
        double MapY(double y) => h - (y - yMin) / (yMax - yMin) * h;

        // 网格（整数刻度）
        var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(0xE3, 0xEA, 0xF3)), 1);
        gridPen.Freeze();
        var labelBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x65, 0x77));
        labelBrush.Freeze();
        var typeface = new Typeface("Microsoft YaHei UI, Microsoft YaHei, sans-serif");
        double stepX = NiceStep(xMax - xMin);
        double stepY = NiceStep(yMax - yMin);
        for (double gx = Math.Ceiling(xMin / stepX) * stepX; gx <= xMax; gx += stepX)
        {
            double px = MapX(gx);
            dc.DrawLine(gridPen, new Point(px, 0), new Point(px, h));
        }
        for (double gy = Math.Ceiling(yMin / stepY) * stepY; gy <= yMax; gy += stepY)
        {
            double py = MapY(gy);
            dc.DrawLine(gridPen, new Point(0, py), new Point(w, py));
        }

        // 坐标轴 + 箭头 + 刻度数字
        var axisPen = new Pen(new SolidColorBrush(Color.FromRgb(0x1C, 0x24, 0x36)), 1.6);
        axisPen.Freeze();
        double ox = Math.Clamp(MapX(0), 0, w);
        double oy = Math.Clamp(MapY(0), 0, h);
        if (xMin < 0 && xMax > 0)
        {
            dc.DrawLine(axisPen, new Point(ox, h), new Point(ox, 6));
            dc.DrawLine(axisPen, new Point(ox, 2), new Point(ox - 5, 14));
            dc.DrawLine(axisPen, new Point(ox, 2), new Point(ox + 5, 14));
            DrawText(dc, "y", ox + 6, 2, 14, labelBrush, typeface);
        }
        if (yMin < 0 && yMax > 0)
        {
            dc.DrawLine(axisPen, new Point(0, oy), new Point(w - 6, oy));
            dc.DrawLine(axisPen, new Point(w - 2, oy), new Point(w - 14, oy - 5));
            dc.DrawLine(axisPen, new Point(w - 2, oy), new Point(w - 14, oy + 5));
            DrawText(dc, "x", w - 16, oy + 4, 14, labelBrush, typeface);
        }
        for (double gx = Math.Ceiling(xMin / stepX) * stepX; gx <= xMax; gx += stepX)
        {
            if (Math.Abs(gx) < 1e-9) continue;
            DrawText(dc, Fmt(gx), MapX(gx) - 10, oy + 3, 11, labelBrush, typeface);
        }
        for (double gy = Math.Ceiling(yMin / stepY) * stepY; gy <= yMax; gy += stepY)
        {
            if (Math.Abs(gy) < 1e-9) continue;
            DrawText(dc, Fmt(gy), ox + 4, MapY(gy) - 8, 11, labelBrush, typeface);
        }

        if (!Expr.TryCompile(d.Expr, out var f, out _) || f == null)
        {
            DrawText(dc, "表达式有误", 10, 8, 14, Brushes.Red, typeface);
            return;
        }

        // 曲线（断点分段）
        Color curveColor;
        try { curveColor = (Color)ColorConverter.ConvertFromString(d.Color); }
        catch { curveColor = Colors.Blue; }
        var curvePen = new Pen(new SolidColorBrush(curveColor), 2.6)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        curvePen.Freeze();
        const int samples = 600;
        Point? prev = null;
        double prevY = double.NaN;
        for (int i = 0; i <= samples; i++)
        {
            double x = xMin + (xMax - xMin) * i / samples;
            double y;
            try { y = f(x); } catch { y = double.NaN; }
            bool ok = double.IsFinite(y) && y >= yMin - (yMax - yMin) && y <= yMax + (yMax - yMin);
            if (!ok || (prev != null && Math.Abs(y - prevY) > (yMax - yMin) * 1.5))
            {
                prev = null;
                prevY = y;
                continue;
            }
            var pt = new Point(MapX(x), MapY(Math.Clamp(y, yMin - 1, yMax + 1)));
            if (prev != null) dc.DrawLine(curvePen, prev.Value, pt);
            prev = pt;
            prevY = y;
        }

        // 零点标注
        if (d.ShowRoots && yMin < 0 && yMax > 0)
        {
            var rootBrush = new SolidColorBrush(Color.FromRgb(0xED, 0x40, 0x49));
            rootBrush.Freeze();
            foreach (double r in Expr.FindRoots(f, xMin, xMax))
            {
                double px = MapX(r);
                dc.DrawEllipse(rootBrush, null, new Point(px, oy), 4.5, 4.5);
                DrawText(dc, Fmt(r), px - 12, oy - 22, 12, rootBrush, typeface);
            }
        }

        // 表达式标题
        DrawText(dc, "y = " + d.Expr, 10, 6, 14,
            new SolidColorBrush(curveColor), typeface);
    }

    private static double NiceStep(double range)
    {
        double raw = range / 8;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(raw, 1e-9))));
        foreach (double m in new[] { 1, 2, 5, 10 })
            if (raw <= m * mag) return m * mag;
        return 10 * mag;
    }

    private static string Fmt(double v) =>
        Math.Abs(v - Math.Round(v)) < 1e-9
            ? Math.Round(v).ToString(CultureInfo.InvariantCulture)
            : v.ToString("0.##", CultureInfo.InvariantCulture);

    private static void DrawText(DrawingContext dc, string text, double x, double y,
                                 double size, Brush brush, Typeface typeface)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, typeface, size, brush, 1.0);
        dc.DrawText(ft, new Point(x, y));
    }
}
