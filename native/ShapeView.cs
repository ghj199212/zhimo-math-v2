using System.Windows;
using System.Windows.Media;

namespace ZhimoMath;

/// <summary>
/// 数学图形元素视图：矢量绘制 16 种图形，支持描边色/粗细/填充色。
/// 图形面板的小预览图也用它（同一套绘制，所见即所得）。
/// </summary>
public sealed class ShapeView : FrameworkElement
{
    private readonly ElementData _el;

    public ShapeView(ElementData el)
    {
        _el = el;
        Width = el.W;
        Height = el.H;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        // 透明底保证整个图形区域可触控选中/拖动（不只是描边）
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var stroke = MainWindow.ParseColor(_el.Color);
        var pen = new Pen(new SolidColorBrush(stroke), Math.Max(1, _el.StrokeWidth))
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        Brush? fill = string.IsNullOrEmpty(_el.FillColor)
            ? null
            : new SolidColorBrush(MainWindow.ParseColor(_el.FillColor));
        fill?.Freeze();

        double cx = w / 2, cy = h / 2;
        double pad = Math.Max(4, _el.StrokeWidth);
        double x = pad, y = pad, iw = w - pad * 2, ih = h - pad * 2;

        Geometry Poly(IEnumerable<Point> pts, bool close = true)
        {
            var list = pts.ToList();
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(list[0], fill != null && close, close);
                for (int i = 1; i < list.Count; i++) ctx.LineTo(list[i], true, false);
            }
            geo.Freeze();
            return geo;
        }

        void Line(double x1, double y1, double x2, double y2, Pen? p = null) =>
            dc.DrawLine(p ?? pen, new Point(x1, y1), new Point(x2, y2));

        var dashPen = new Pen(new SolidColorBrush(stroke), Math.Max(1, _el.StrokeWidth))
        {
            DashStyle = DashStyles.Dash,
        };
        dashPen.Freeze();

        void ArrowHead(double tipX, double tipY, double angle)
        {
            double s = Math.Min(20, Math.Min(w, h) * 0.22 + 6);
            Line(tipX, tipY, tipX - s * Math.Cos(angle - 0.42), tipY - s * Math.Sin(angle - 0.42));
            Line(tipX, tipY, tipX - s * Math.Cos(angle + 0.42), tipY - s * Math.Sin(angle + 0.42));
        }

        List<Point> EllipsePts(double ecx, double ecy, double rx, double ry,
                               double from = 0, double to = Math.PI * 2, int n = 64)
        {
            var list = new List<Point>();
            for (int i = 0; i <= n; i++)
            {
                double a = from + (to - from) * i / n;
                list.Add(new Point(ecx + rx * Math.Cos(a), ecy + ry * Math.Sin(a)));
            }
            return list;
        }

        List<Point> PolygonPts(int sides, double rotation = -Math.PI / 2)
        {
            var pts = new List<Point>();
            for (int i = 0; i < sides; i++)
            {
                double a = rotation + i * Math.PI * 2 / sides;
                pts.Add(new Point(cx + iw / 2 * Math.Cos(a), cy + ih / 2 * Math.Sin(a)));
            }
            return pts;
        }

        switch (_el.ShapeKind)
        {
            case "line":
                Line(x, cy, x + iw, cy);
                break;
            case "arrow":
                Line(x, cy, x + iw, cy);
                ArrowHead(x + iw, cy, 0);
                break;
            case "point":
                dc.DrawEllipse(new SolidColorBrush(stroke), null,
                    new Point(cx, cy), Math.Max(5, _el.StrokeWidth * 2.2),
                    Math.Max(5, _el.StrokeWidth * 2.2));
                break;
            case "axes":
            {
                double ox = x + iw * 0.18, oy = y + ih * 0.82;
                Line(x, oy, x + iw, oy);
                ArrowHead(x + iw, oy, 0);
                Line(ox, y + ih, ox, y);
                ArrowHead(ox, y, -Math.PI / 2);
                double step = Math.Min(iw, ih) / 6;
                if (step > 8)
                {
                    for (double tx = ox + step; tx < x + iw - 6; tx += step)
                        Line(tx, oy - 4, tx, oy + 4);
                    for (double ty = oy - step; ty > y + 6; ty -= step)
                        Line(ox - 4, ty, ox + 4, ty);
                }
                break;
            }
            case "grid":
            {
                var gridPen = new Pen(
                    new SolidColorBrush(Color.FromRgb(0x9F, 0xB3, 0xCC)),
                    Math.Max(1, _el.StrokeWidth * 0.6));
                gridPen.Freeze();
                double step = Math.Max(14, Math.Min(iw, ih) / 6);
                for (double gx = x; gx <= x + iw + 1; gx += step) Line(gx, y, gx, y + ih, gridPen);
                for (double gy = y; gy <= y + ih + 1; gy += step) Line(x, gy, x + iw, gy, gridPen);
                break;
            }
            case "triangle":
                dc.DrawGeometry(fill, pen, Poly(new[]
                {
                    new Point(cx, y), new Point(x + iw, y + ih), new Point(x, y + ih),
                }));
                break;
            case "rightTriangle":
            {
                dc.DrawGeometry(fill, pen, Poly(new[]
                {
                    new Point(x, y), new Point(x, y + ih), new Point(x + iw, y + ih),
                }));
                double s = Math.Min(iw, ih) * 0.16;
                dc.DrawGeometry(null, pen, Poly(new[]
                {
                    new Point(x + s, y + ih), new Point(x + s, y + ih - s),
                    new Point(x, y + ih - s),
                }, close: false));
                break;
            }
            case "rect":
                dc.DrawRectangle(fill, pen, new Rect(x, y, iw, ih));
                break;
            case "ellipse":
                dc.DrawEllipse(fill, pen, new Point(cx, cy), iw / 2, ih / 2);
                break;
            case "pentagon":
                dc.DrawGeometry(fill, pen, Poly(PolygonPts(5)));
                break;
            case "hexagon":
                dc.DrawGeometry(fill, pen, Poly(PolygonPts(6, 0)));
                break;
            case "cuboid":
            {
                double dx = iw * 0.28, dy = -ih * 0.24;
                double fx = x, fy = y + ih * 0.24, fw = iw * 0.72, fh = ih * 0.76;
                dc.DrawRectangle(fill, pen, new Rect(fx, fy, fw, fh));
                Line(fx + dx, fy + dy, fx + fw + dx, fy + dy);
                Line(fx + fw + dx, fy + dy, fx + fw + dx, fy + fh + dy);
                Line(fx, fy, fx + dx, fy + dy);
                Line(fx + fw, fy, fx + fw + dx, fy + dy);
                Line(fx + fw, fy + fh, fx + fw + dx, fy + fh + dy);
                Line(fx, fy + fh, fx + dx, fy + fh + dy, dashPen);
                Line(fx + dx, fy + dy, fx + dx, fy + fh + dy, dashPen);
                Line(fx + dx, fy + fh + dy, fx + fw + dx, fy + fh + dy, dashPen);
                break;
            }
            case "cylinder":
            {
                double rx = iw / 2, ry = ih * 0.14;
                double topY = y + ry, botY = y + ih - ry;
                if (fill != null)
                    dc.DrawRectangle(fill, null, new Rect(x, topY, iw, botY - topY));
                dc.DrawEllipse(fill, pen, new Point(cx, topY), rx, ry);
                Line(x, topY, x, botY);
                Line(x + iw, topY, x + iw, botY);
                dc.DrawGeometry(fill, pen, Poly(EllipsePts(cx, botY, rx, ry, 0, Math.PI), close: false));
                dc.DrawGeometry(null, dashPen,
                    Poly(EllipsePts(cx, botY, rx, ry, Math.PI, Math.PI * 2, 36), close: false));
                break;
            }
            case "cone":
            {
                double rx = iw / 2, ry = ih * 0.14;
                double botY = y + ih - ry;
                if (fill != null)
                    dc.DrawGeometry(fill, null, Poly(new[]
                    {
                        new Point(cx, y), new Point(x + iw, botY), new Point(x, botY),
                    }));
                Line(cx, y, x, botY);
                Line(cx, y, x + iw, botY);
                dc.DrawGeometry(null, pen, Poly(EllipsePts(cx, botY, rx, ry, 0, Math.PI), close: false));
                dc.DrawGeometry(null, dashPen,
                    Poly(EllipsePts(cx, botY, rx, ry, Math.PI, Math.PI * 2, 36), close: false));
                break;
            }
            case "sphere":
            {
                double r = Math.Min(iw, ih) / 2;
                dc.DrawEllipse(fill, pen, new Point(cx, cy), r, r);
                dc.DrawGeometry(null, pen,
                    Poly(EllipsePts(cx, cy, r, r * 0.32, 0, Math.PI), close: false));
                dc.DrawGeometry(null, dashPen,
                    Poly(EllipsePts(cx, cy, r, r * 0.32, Math.PI, Math.PI * 2, 36), close: false));
                break;
            }
            case "pyramid":
            {
                double dx = iw * 0.3, dy = -ih * 0.16;
                double fx = x, fy = y + ih * 0.62, fw = iw * 0.7, fh = ih * 0.38;
                var apex = new Point(cx, y);
                var a = new Point(fx, fy + fh);
                var b = new Point(fx + fw, fy + fh);
                var c = new Point(fx + fw + dx, fy + dy);
                var d = new Point(fx + dx, fy + dy);
                dc.DrawGeometry(fill, pen, Poly(new[] { a, b, c, apex }));
                Line(apex.X, apex.Y, b.X, b.Y);
                Line(c.X, c.Y, d.X, d.Y);
                Line(a.X, a.Y, d.X, d.Y, dashPen);
                Line(apex.X, apex.Y, d.X, d.Y, dashPen);
                break;
            }
            default:
                dc.DrawRectangle(fill, pen, new Rect(x, y, iw, ih));
                break;
        }
    }
}
