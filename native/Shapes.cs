using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;

namespace ZhimoMath;

/// <summary>
/// 16 种数学图形，以 Stroke 集合插入画布（可套索移动/缩放/删除）。
/// 虚线（立体图形隐藏边）通过把线段切成短段模拟，DrawingAttributes 本身无虚线。
/// </summary>
public static class Shapes
{
    public static readonly (string Kind, string Label)[] All =
    {
        ("line", "线段"), ("arrow", "箭头"), ("point", "实心点"), ("axes", "坐标系"),
        ("grid", "网格"), ("triangle", "三角形"), ("rightTriangle", "直角三角形"),
        ("rect", "矩形"), ("ellipse", "圆与椭圆"), ("pentagon", "五边形"),
        ("hexagon", "六边形"), ("cuboid", "长方体"), ("cylinder", "圆柱"),
        ("cone", "圆锥"), ("sphere", "球"), ("pyramid", "四棱锥"),
    };

    /// <summary>在包围盒 (x,y,w,h) 内生成图形笔迹。</summary>
    public static StrokeCollection Build(string kind, double x, double y, double w, double h,
                                         DrawingAttributes pen)
    {
        var strokes = new StrokeCollection();
        double cx = x + w / 2, cy = y + h / 2;

        void Add(IEnumerable<Point> pts, bool fit = false, DrawingAttributes? attrs = null) =>
            strokes.Add(Recognizer.Polyline(pts, attrs ?? pen, fit));

        void Line(double x1, double y1, double x2, double y2, DrawingAttributes? attrs = null) =>
            Add(new[] { new Point(x1, y1), new Point(x2, y2) }, attrs: attrs);

        void Dashed(double x1, double y1, double x2, double y2)
        {
            double len = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
            int n = Math.Max(1, (int)(len / 14));
            for (int i = 0; i < n; i++)
            {
                double t0 = (double)i / n, t1 = Math.Min(1, t0 + 0.55 / n);
                Line(x1 + (x2 - x1) * t0, y1 + (y2 - y1) * t0,
                     x1 + (x2 - x1) * t1, y1 + (y2 - y1) * t1);
            }
        }

        void ArrowHead(double tipX, double tipY, double angle)
        {
            double s = 18;
            Line(tipX, tipY, tipX - s * Math.Cos(angle - 0.42), tipY - s * Math.Sin(angle - 0.42));
            Line(tipX, tipY, tipX - s * Math.Cos(angle + 0.42), tipY - s * Math.Sin(angle + 0.42));
        }

        List<Point> EllipsePts(double ecx, double ecy, double rx, double ry,
                               double from = 0, double to = Math.PI * 2, int n = 72)
        {
            var list = new List<Point>();
            for (int i = 0; i <= n; i++)
            {
                double a = from + (to - from) * i / n;
                list.Add(new Point(ecx + rx * Math.Cos(a), ecy + ry * Math.Sin(a)));
            }
            return list;
        }

        void Polygon(int sides, double rotation = -Math.PI / 2)
        {
            var pts = new List<Point>();
            for (int i = 0; i <= sides; i++)
            {
                double a = rotation + i * Math.PI * 2 / sides;
                pts.Add(new Point(cx + w / 2 * Math.Cos(a), cy + h / 2 * Math.Sin(a)));
            }
            Add(pts);
        }

        switch (kind)
        {
            case "line":
                Line(x, cy, x + w, cy);
                break;
            case "arrow":
                Line(x, cy, x + w, cy);
                ArrowHead(x + w, cy, 0);
                break;
            case "point":
            {
                var attrs = pen.Clone();
                attrs.Width = attrs.Height = Math.Max(10, pen.Width * 3);
                Add(new[] { new Point(cx, cy), new Point(cx + 0.1, cy) }, attrs: attrs);
                break;
            }
            case "axes":
            {
                // x 轴、y 轴（原点居中偏左下）、箭头、刻度
                double ox = x + w * 0.18, oy = y + h * 0.82;
                Line(x, oy, x + w, oy);
                ArrowHead(x + w, oy, 0);
                Line(ox, y + h, ox, y);
                ArrowHead(ox, y, -Math.PI / 2);
                double step = Math.Min(w, h) / 6;
                for (double tx = ox + step; tx < x + w - 8; tx += step)
                    Line(tx, oy - 5, tx, oy + 5);
                for (double ty = oy - step; ty > y + 8; ty -= step)
                    Line(ox - 5, ty, ox + 5, ty);
                break;
            }
            case "grid":
            {
                var attrs = pen.Clone();
                attrs.Color = Color.FromRgb(0xB9, 0xC6, 0xD8);
                attrs.Width = attrs.Height = Math.Max(1, pen.Width * 0.6);
                double step = 40;
                for (double gx = x; gx <= x + w + 1; gx += step) Line(gx, y, gx, y + h, attrs);
                for (double gy = y; gy <= y + h + 1; gy += step) Line(x, gy, x + w, gy, attrs);
                break;
            }
            case "triangle":
                Add(new[]
                {
                    new Point(cx, y), new Point(x + w, y + h),
                    new Point(x, y + h), new Point(cx, y),
                });
                break;
            case "rightTriangle":
            {
                Add(new[]
                {
                    new Point(x, y), new Point(x, y + h),
                    new Point(x + w, y + h), new Point(x, y),
                });
                // 直角标记
                double s = Math.Min(w, h) * 0.14;
                Add(new[]
                {
                    new Point(x + s, y + h), new Point(x + s, y + h - s), new Point(x, y + h - s),
                });
                break;
            }
            case "rect":
                Add(new[]
                {
                    new Point(x, y), new Point(x + w, y), new Point(x + w, y + h),
                    new Point(x, y + h), new Point(x, y),
                });
                break;
            case "ellipse":
                Add(EllipsePts(cx, cy, w / 2, h / 2), fit: true);
                break;
            case "pentagon":
                Polygon(5);
                break;
            case "hexagon":
                Polygon(6, 0);
                break;
            case "cuboid":
            {
                double dx = w * 0.28, dy = -h * 0.24;
                double fx = x, fy = y + h * 0.24, fw = w * 0.72, fh = h * 0.76;
                // 前面
                Add(new[]
                {
                    new Point(fx, fy), new Point(fx + fw, fy), new Point(fx + fw, fy + fh),
                    new Point(fx, fy + fh), new Point(fx, fy),
                });
                // 后面可见边
                Line(fx + dx, fy + dy, fx + fw + dx, fy + dy);
                Line(fx + fw + dx, fy + dy, fx + fw + dx, fy + fh + dy);
                Line(fx, fy, fx + dx, fy + dy);
                Line(fx + fw, fy, fx + fw + dx, fy + dy);
                Line(fx + fw, fy + fh, fx + fw + dx, fy + fh + dy);
                // 隐藏边虚线
                Dashed(fx, fy + fh, fx + dx, fy + fh + dy);
                Dashed(fx + dx, fy + dy, fx + dx, fy + fh + dy);
                Dashed(fx + dx, fy + fh + dy, fx + fw + dx, fy + fh + dy);
                break;
            }
            case "cylinder":
            {
                double rx = w / 2, ry = h * 0.14;
                double topY = y + ry, botY = y + h - ry;
                Add(EllipsePts(cx, topY, rx, ry), fit: true);
                Line(x, topY, x, botY);
                Line(x + w, topY, x + w, botY);
                Add(EllipsePts(cx, botY, rx, ry, 0, Math.PI), fit: true);          // 底前半实线
                var back = EllipsePts(cx, botY, rx, ry, Math.PI, Math.PI * 2, 36); // 底后半虚线
                for (int i = 0; i + 1 < back.Count; i += 4)
                    Line(back[i].X, back[i].Y, back[Math.Min(i + 2, back.Count - 1)].X,
                         back[Math.Min(i + 2, back.Count - 1)].Y);
                break;
            }
            case "cone":
            {
                double rx = w / 2, ry = h * 0.14;
                double botY = y + h - ry;
                Line(cx, y, x, botY);
                Line(cx, y, x + w, botY);
                Add(EllipsePts(cx, botY, rx, ry, 0, Math.PI), fit: true);
                var back = EllipsePts(cx, botY, rx, ry, Math.PI, Math.PI * 2, 36);
                for (int i = 0; i + 1 < back.Count; i += 4)
                    Line(back[i].X, back[i].Y, back[Math.Min(i + 2, back.Count - 1)].X,
                         back[Math.Min(i + 2, back.Count - 1)].Y);
                break;
            }
            case "sphere":
            {
                double r = Math.Min(w, h) / 2;
                Add(EllipsePts(cx, cy, r, r), fit: true);
                Add(EllipsePts(cx, cy, r, r * 0.32, 0, Math.PI), fit: true);
                var back = EllipsePts(cx, cy, r, r * 0.32, Math.PI, Math.PI * 2, 36);
                for (int i = 0; i + 1 < back.Count; i += 4)
                    Line(back[i].X, back[i].Y, back[Math.Min(i + 2, back.Count - 1)].X,
                         back[Math.Min(i + 2, back.Count - 1)].Y);
                break;
            }
            case "pyramid":
            {
                double dx = w * 0.3, dy = -h * 0.16;
                double fx = x, fy = y + h * 0.62, fw = w * 0.7, fh = h * 0.38;
                var apex = new Point(cx, y);
                var a = new Point(fx, fy + fh);              // 前左
                var b = new Point(fx + fw, fy + fh);         // 前右
                var c = new Point(fx + fw + dx, fy + dy);    // 后右
                var d = new Point(fx + dx, fy + dy);         // 后左
                Add(new[] { a, b, c, apex, a });
                Line(apex.X, apex.Y, b.X, b.Y);
                Line(c.X, c.Y, d.X, d.Y);
                Dashed(a.X, a.Y, d.X, d.Y);
                Dashed(apex.X, apex.Y, d.X, d.Y);
                break;
            }
        }
        return strokes;
    }
}
