using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;

namespace ZhimoMath;

/// <summary>
/// 停顿修正识别（简化移植自 Tauri 版 recognize.ts 的思路）：
/// 只识别直线 / 矩形（四边形）/ 三角形 / 圆与椭圆。
/// 调用方保证：笔停稳满 0.5 秒才调用；小字笔画（包围盒 &lt; 50px）直接放弃，正常书写绝不改动。
/// 识别失败返回 null，保留原始笔迹。
/// </summary>
public static class Recognizer
{
    public static StrokeCollection? Recognize(IReadOnlyList<Point> pts, DrawingAttributes pen)
    {
        if (pts.Count < 8) return null;

        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double w = maxX - minX, h = maxY - minY;
        if (Math.Max(w, h) < 50) return null;                 // 小字不修正

        var start = pts[0];
        var end = pts[^1];
        double gap = Dist(start, end);
        bool closed = gap < 0.28 * Math.Max(w, h) && w > 40 && h > 40;

        if (!closed)
        {
            // 直线：所有点到首尾连线的最大偏离足够小
            double len = gap;
            if (len < 60) return null;
            double maxDev = 0;
            foreach (var p in pts) maxDev = Math.Max(maxDev, DistToSegment(p, start, end));
            if (maxDev <= Math.Max(7, 0.045 * len))
            {
                // 端点投影到拟合方向上，避免手抖缩短
                return One(Polyline(new[] { start, end }, pen, fitToCurve: false));
            }
            return null;
        }

        // 闭合图形：先试椭圆拟合，再试多边形角点
        double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
        double rx = w / 2, ry = h / 2;
        double errSum = 0;
        foreach (var p in pts)
        {
            double nx = (p.X - cx) / rx, ny = (p.Y - cy) / ry;
            errSum += Math.Abs(nx * nx + ny * ny - 1);
        }
        double ellipseErr = errSum / pts.Count;

        var corners = FindCorners(pts, Math.Max(w, h));

        if (corners.Count == 3 && ellipseErr > 0.22)
        {
            return One(Polyline(Close(corners), pen, fitToCurve: false));
        }
        if (corners.Count == 4 && ellipseErr > 0.22)
        {
            // 近似轴对齐时吸附为包围盒矩形，否则用四角点四边形
            bool axisAligned = corners.All(c =>
                (Math.Abs(c.X - minX) < 0.12 * w || Math.Abs(c.X - maxX) < 0.12 * w) &&
                (Math.Abs(c.Y - minY) < 0.12 * h || Math.Abs(c.Y - maxY) < 0.12 * h));
            var rect = axisAligned
                ? new[]
                  {
                      new Point(minX, minY), new Point(maxX, minY),
                      new Point(maxX, maxY), new Point(minX, maxY), new Point(minX, minY),
                  }
                : Close(corners);
            return One(Polyline(rect, pen, fitToCurve: false));
        }
        if (ellipseErr <= 0.38)
        {
            var ellipse = new List<Point>();
            for (int i = 0; i <= 72; i++)
            {
                double a = i / 72.0 * Math.PI * 2;
                ellipse.Add(new Point(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)));
            }
            return One(Polyline(ellipse, pen, fitToCurve: true));
        }
        if (corners.Count == 3) return One(Polyline(Close(corners), pen, fitToCurve: false));
        if (corners.Count == 4) return One(Polyline(Close(corners), pen, fitToCurve: false));
        return null;
    }

    /// <summary>Douglas-Peucker 简化后取角点（闭合曲线）。</summary>
    private static List<Point> FindCorners(IReadOnlyList<Point> pts, double size)
    {
        // 先按距离抽稀，避免点太密
        var sparse = new List<Point> { pts[0] };
        foreach (var p in pts)
            if (Dist(p, sparse[^1]) >= 4) sparse.Add(p);
        if (sparse.Count < 6) return new List<Point>();

        var simplified = DouglasPeucker(sparse, 0.055 * size);
        // 去掉与首点重合的末点
        if (simplified.Count > 1 && Dist(simplified[0], simplified[^1]) < 0.1 * size)
            simplified.RemoveAt(simplified.Count - 1);
        // 合并过近的相邻角点
        var merged = new List<Point>();
        foreach (var p in simplified)
        {
            if (merged.Count == 0 || Dist(p, merged[^1]) >= 0.14 * size) merged.Add(p);
        }
        if (merged.Count > 1 && Dist(merged[0], merged[^1]) < 0.14 * size)
            merged.RemoveAt(merged.Count - 1);
        return merged;
    }

    private static List<Point> DouglasPeucker(IReadOnlyList<Point> pts, double eps)
    {
        if (pts.Count <= 2) return pts.ToList();
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            double maxD = 0;
            int idx = -1;
            for (int i = a + 1; i < b; i++)
            {
                double d = DistToSegment(pts[i], pts[a], pts[b]);
                if (d > maxD) { maxD = d; idx = i; }
            }
            if (idx > 0 && maxD > eps)
            {
                keep[idx] = true;
                stack.Push((a, idx));
                stack.Push((idx, b));
            }
        }
        var result = new List<Point>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) result.Add(pts[i]);
        return result;
    }

    private static Point[] Close(List<Point> corners)
    {
        var list = corners.ToList();
        list.Add(corners[0]);
        return list.ToArray();
    }

    private static StrokeCollection One(Stroke s) => new() { s };

    public static Stroke Polyline(IEnumerable<Point> points, DrawingAttributes pen, bool fitToCurve)
    {
        var stylusPoints = new StylusPointCollection();
        foreach (var p in points) stylusPoints.Add(new StylusPoint(p.X, p.Y));
        var attrs = pen.Clone();
        attrs.FitToCurve = fitToCurve;
        attrs.IgnorePressure = true;
        attrs.IsHighlighter = false;
        return new Stroke(stylusPoints, attrs);
    }

    private static double Dist(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double DistToSegment(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double len2 = dx * dx + dy * dy;
        if (len2 < 1e-9) return Dist(p, a);
        double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
        return Dist(p, new Point(a.X + t * dx, a.Y + t * dy));
    }
}
