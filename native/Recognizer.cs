using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;

namespace ZhimoMath;

/// <summary>
/// 停顿修正识别（简化移植自 Tauri 版 recognize.ts 的思路）：
/// 识别直线 / 矩形（四边形）/ 三角形 / 圆与椭圆 / 抛物线 / 正弦线 / 圆弧。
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
                return One(Polyline(new[] { start, end }, pen, fitToCurve: false));
            }
            // 开放曲线：依次试正弦 / 抛物线 / 圆弧，阈值保守，拟合不好保留原迹
            return TrySine(pts, pen, w, h)
                   ?? TryParabola(pts, pen, w, h)
                   ?? TryArc(pts, pen, w, h);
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


    // ---------- 开放曲线拟合（抛物线 / 正弦 / 圆弧） ----------

    /// <summary>最小二乘拟合 y = a*x^2 + b*x + c（或交换 x/y），残差足够小才接受。</summary>
    private static StrokeCollection? TryParabola(IReadOnlyList<Point> pts, DrawingAttributes pen,
                                                 double w, double h)
    {
        if (w < 90 || h < 45) return null;
        // 以 x 为自变量要求 x 大体单调
        bool monoX = Monotonic(pts.Select(p => p.X));
        bool monoY = Monotonic(pts.Select(p => p.Y));
        if (monoX && FitQuadratic(pts.Select(p => p.X), pts.Select(p => p.Y),
                                  out double a, out double b, out double c, out double rms)
            && Math.Abs(a) > 1e-5 && rms <= Math.Max(6, 0.05 * h))
        {
            double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X);
            var curve = new List<Point>();
            for (int i = 0; i <= 60; i++)
            {
                double x = x0 + (x1 - x0) * i / 60;
                curve.Add(new Point(x, a * x * x + b * x + c));
            }
            return One(Polyline(curve, pen, fitToCurve: true));
        }
        if (monoY && FitQuadratic(pts.Select(p => p.Y), pts.Select(p => p.X),
                                  out a, out b, out c, out rms)
            && Math.Abs(a) > 1e-5 && rms <= Math.Max(6, 0.05 * w))
        {
            double y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
            var curve = new List<Point>();
            for (int i = 0; i <= 60; i++)
            {
                double y = y0 + (y1 - y0) * i / 60;
                curve.Add(new Point(a * y * y + b * y + c, y));
            }
            return One(Polyline(curve, pen, fitToCurve: true));
        }
        return null;
    }

    private static bool Monotonic(IEnumerable<double> values)
    {
        double prev = double.NaN;
        int up = 0, down = 0;
        foreach (double v in values)
        {
            if (!double.IsNaN(prev))
            {
                if (v > prev + 1) up++;
                else if (v < prev - 1) down++;
            }
            prev = v;
        }
        int total = up + down;
        return total > 0 && Math.Max(up, down) >= total * 0.92;
    }

    private static bool FitQuadratic(IEnumerable<double> xsEnum, IEnumerable<double> ysEnum,
        out double a, out double b, out double c, out double rms)
    {
        a = b = c = 0; rms = double.MaxValue;
        var xs = xsEnum.ToList();
        var ys = ysEnum.ToList();
        // 中心化改善数值条件
        double mx = xs.Average();
        double sx = Math.Max(1, xs.Max() - xs.Min());
        var u = xs.Select(x => (x - mx) / sx).ToList();
        // 法方程 3x3
        double[,] m = new double[3, 3];
        double[] v = new double[3];
        for (int i = 0; i < u.Count; i++)
        {
            double[] basis = { u[i] * u[i], u[i], 1 };
            for (int r = 0; r < 3; r++)
            {
                for (int col = 0; col < 3; col++) m[r, col] += basis[r] * basis[col];
                v[r] += basis[r] * ys[i];
            }
        }
        if (!Solve3(m, v, out double[] sol)) return false;
        double A = sol[0], B = sol[1], C = sol[2];
        // 还原到原坐标：y = A*((x-mx)/sx)^2 + B*(x-mx)/sx + C
        a = A / (sx * sx);
        b = B / sx - 2 * A * mx / (sx * sx);
        c = C - B * mx / sx + A * mx * mx / (sx * sx);
        double sum = 0;
        for (int i = 0; i < xs.Count; i++)
        {
            double d = ys[i] - (a * xs[i] * xs[i] + b * xs[i] + c);
            sum += d * d;
        }
        rms = Math.Sqrt(sum / xs.Count);
        return true;
    }

    private static bool Solve3(double[,] m, double[] v, out double[] sol)
    {
        sol = new double[3];
        var aug = new double[3, 4];
        for (int r = 0; r < 3; r++)
        {
            for (int col = 0; col < 3; col++) aug[r, col] = m[r, col];
            aug[r, 3] = v[r];
        }
        for (int col = 0; col < 3; col++)
        {
            int piv = col;
            for (int r = col + 1; r < 3; r++)
                if (Math.Abs(aug[r, col]) > Math.Abs(aug[piv, col])) piv = r;
            if (Math.Abs(aug[piv, col]) < 1e-12) return false;
            for (int k = 0; k < 4; k++) (aug[col, k], aug[piv, k]) = (aug[piv, k], aug[col, k]);
            for (int r = 0; r < 3; r++)
            {
                if (r == col) continue;
                double f = aug[r, col] / aug[col, col];
                for (int k = col; k < 4; k++) aug[r, k] -= f * aug[col, k];
            }
        }
        for (int i = 0; i < 3; i++) sol[i] = aug[i, 3] / aug[i, i];
        return true;
    }

    /// <summary>正弦拟合：估计周期后线性拟合 A*sin(kx)+B*cos(kx)+C。</summary>
    private static StrokeCollection? TrySine(IReadOnlyList<Point> pts, DrawingAttributes pen,
                                             double w, double h)
    {
        if (w < 160 || h < 45) return null;
        if (!Monotonic(pts.Select(p => p.X))) return null;
        double x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X);
        double bestRms = double.MaxValue;
        double bestK = 0, bestA = 0, bestB = 0, bestC = 0;
        // 周期数 0.5~3 扫描
        for (double periods = 0.5; periods <= 3.01; periods += 0.05)
        {
            double k = 2 * Math.PI * periods / (x1 - x0);
            // 线性最小二乘 [sin(kx), cos(kx), 1]
            double[,] m = new double[3, 3];
            double[] v = new double[3];
            foreach (var p in pts)
            {
                double[] basis = { Math.Sin(k * p.X), Math.Cos(k * p.X), 1 };
                for (int r = 0; r < 3; r++)
                {
                    for (int col = 0; col < 3; col++) m[r, col] += basis[r] * basis[col];
                    v[r] += basis[r] * p.Y;
                }
            }
            if (!Solve3(m, v, out double[] sol)) continue;
            double sum = 0;
            foreach (var p in pts)
            {
                double d = p.Y - (sol[0] * Math.Sin(k * p.X) + sol[1] * Math.Cos(k * p.X) + sol[2]);
                sum += d * d;
            }
            double rms = Math.Sqrt(sum / pts.Count);
            if (rms < bestRms)
            {
                bestRms = rms; bestK = k; bestA = sol[0]; bestB = sol[1]; bestC = sol[2];
            }
        }
        double amp = Math.Sqrt(bestA * bestA + bestB * bestB);
        if (amp < 18 || bestRms > Math.Max(6, 0.09 * h)) return null;
        var curve = new List<Point>();
        for (int i = 0; i <= 120; i++)
        {
            double x = x0 + (x1 - x0) * i / 120;
            curve.Add(new Point(x, bestA * Math.Sin(bestK * x) + bestB * Math.Cos(bestK * x) + bestC));
        }
        return One(Polyline(curve, pen, fitToCurve: true));
    }

    /// <summary>圆弧拟合：代数圆拟合（Kasa），残差小且弧角适中才接受。</summary>
    private static StrokeCollection? TryArc(IReadOnlyList<Point> pts, DrawingAttributes pen,
                                            double w, double h)
    {
        if (Math.Max(w, h) < 80) return null;
        // x^2+y^2 + D x + E y + F = 0 线性最小二乘
        double[,] m = new double[3, 3];
        double[] v = new double[3];
        foreach (var p in pts)
        {
            double[] basis = { p.X, p.Y, 1 };
            double rhs = -(p.X * p.X + p.Y * p.Y);
            for (int r = 0; r < 3; r++)
            {
                for (int col = 0; col < 3; col++) m[r, col] += basis[r] * basis[col];
                v[r] += basis[r] * rhs;
            }
        }
        if (!Solve3(m, v, out double[] sol)) return null;
        double cx = -sol[0] / 2, cy = -sol[1] / 2;
        double r2 = cx * cx + cy * cy - sol[2];
        if (r2 <= 0) return null;
        double radius = Math.Sqrt(r2);
        if (radius < 40 || radius > 4000) return null;
        double sum = 0;
        foreach (var p in pts)
        {
            double d = Dist(p, new Point(cx, cy)) - radius;
            sum += d * d;
        }
        double rms = Math.Sqrt(sum / pts.Count);
        if (rms > Math.Max(5, 0.03 * radius)) return null;

        double a0 = Math.Atan2(pts[0].Y - cy, pts[0].X - cx);
        double a1 = Math.Atan2(pts[^1].Y - cy, pts[^1].X - cx);
        // 按中点方向决定扫过方向
        var mid = pts[pts.Count / 2];
        double am = Math.Atan2(mid.Y - cy, mid.X - cx);
        double sweepCw = NormAngle(a1 - a0);
        double midCw = NormAngle(am - a0);
        double sweep = midCw <= sweepCw ? sweepCw : sweepCw - 2 * Math.PI;
        if (Math.Abs(sweep) < 0.35 || Math.Abs(sweep) > Math.PI * 1.85) return null;
        var curve = new List<Point>();
        int n = Math.Max(24, (int)(Math.Abs(sweep) * 40));
        for (int i = 0; i <= n; i++)
        {
            double a = a0 + sweep * i / n;
            curve.Add(new Point(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a)));
        }
        return One(Polyline(curve, pen, fitToCurve: true));
    }

    private static double NormAngle(double a)
    {
        while (a < 0) a += 2 * Math.PI;
        while (a >= 2 * Math.PI) a -= 2 * Math.PI;
        return a;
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
