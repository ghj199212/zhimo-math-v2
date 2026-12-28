namespace ZhimoMath;

/// <summary>
/// 安全表达式解析器（移植自 Tauri 版 expr.ts）：递归下降，无 eval。
/// 支持 + - * / ^ 括号、隐式乘法、常用函数与常数 pi/e，变量 x。
/// 解析失败抛中文错误信息。
/// </summary>
public static class Expr
{
    private static readonly Dictionary<string, Func<double, double>> Funcs = new()
    {
        ["sin"] = Math.Sin, ["cos"] = Math.Cos, ["tan"] = Math.Tan,
        ["asin"] = Math.Asin, ["acos"] = Math.Acos, ["atan"] = Math.Atan,
        ["sinh"] = Math.Sinh, ["cosh"] = Math.Cosh, ["tanh"] = Math.Tanh,
        ["ln"] = Math.Log, ["log"] = Math.Log10, ["log2"] = Math.Log2,
        ["log10"] = Math.Log10, ["sqrt"] = Math.Sqrt, ["abs"] = Math.Abs,
        ["exp"] = Math.Exp, ["floor"] = Math.Floor, ["ceil"] = Math.Ceiling,
        ["round"] = Math.Round,
    };

    private enum TokKind { Num, Id, Op, End }
    private readonly record struct Tok(TokKind Kind, string V, double N = 0);

    private static List<Tok> Tokenize(string src)
    {
        string s = src.Replace("π", "pi").Replace("×", "*").Replace("÷", "/").Replace("−", "-");
        var toks = new List<Tok>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (char.IsDigit(c) || c == '.')
            {
                int j = i;
                while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '.')) j++;
                string text = s[i..j];
                if (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double n) ||
                    !double.IsFinite(n))
                    throw new FormatException("数字格式不正确：" + text);
                toks.Add(new Tok(TokKind.Num, text, n));
                i = j;
                continue;
            }
            if (char.IsLetter(c))
            {
                int j = i;
                while (j < s.Length && char.IsLetterOrDigit(s[j])) j++;
                toks.Add(new Tok(TokKind.Id, s[i..j].ToLowerInvariant()));
                i = j;
                continue;
            }
            if ("+-*/^(),".Contains(c))
            {
                toks.Add(new Tok(TokKind.Op, c.ToString()));
                i++;
                continue;
            }
            throw new FormatException("不支持的字符：" + c);
        }
        toks.Add(new Tok(TokKind.End, ""));
        return toks;
    }

    /// <summary>编译表达式为函数；失败抛 FormatException（中文信息）。</summary>
    public static Func<double, double> Compile(string src)
    {
        var toks = Tokenize(src);
        int pos = 0;
        Tok Peek() => toks[pos];
        Tok Next() => toks[pos++];
        void Expect(string v)
        {
            if (Next().V != v) throw new FormatException("缺少 " + v);
        }

        Func<double, double> ParseExpr()
        {
            var left = ParseTerm();
            while (Peek().V is "+" or "-")
            {
                string op = Next().V;
                var right = ParseTerm();
                var l = left;
                left = op == "+" ? x => l(x) + right(x) : x => l(x) - right(x);
            }
            return left;
        }

        static bool StartsAtom(Tok t) =>
            t.Kind is TokKind.Num or TokKind.Id || t.V == "(";

        Func<double, double> ParseTerm()
        {
            var left = ParseFactor();
            for (;;)
            {
                if (Peek().V is "*" or "/")
                {
                    string op = Next().V;
                    var right = ParseFactor();
                    var l = left;
                    left = op == "*" ? x => l(x) * right(x) : x => l(x) / right(x);
                }
                else if (StartsAtom(Peek()))
                {
                    var right = ParseFactor();
                    var l = left;
                    left = x => l(x) * right(x);
                }
                else return left;
            }
        }

        Func<double, double> ParseFactor()
        {
            if (Peek().V == "-") { Next(); var f = ParseFactor(); return x => -f(x); }
            if (Peek().V == "+") { Next(); return ParseFactor(); }
            var b = ParseAtom();
            if (Peek().V == "^")
            {
                Next();
                var e = ParseFactor();
                return x => Math.Pow(b(x), e(x));
            }
            return b;
        }

        Func<double, double> ParseAtom()
        {
            var t = Next();
            if (t.Kind == TokKind.Num) { double n = t.N; return _ => n; }
            if (t.V == "(") { var f = ParseExpr(); Expect(")"); return f; }
            if (t.Kind == TokKind.Id)
            {
                if (t.V == "x") return x => x;
                if (t.V == "pi") return _ => Math.PI;
                if (t.V == "e") return _ => Math.E;
                if (Funcs.TryGetValue(t.V, out var fn))
                {
                    if (Peek().V == "(")
                    {
                        Next();
                        var arg = ParseExpr();
                        Expect(")");
                        return x => fn(arg(x));
                    }
                    var a = ParseAtom();
                    return x => fn(a(x));
                }
                throw new FormatException("未知名称：" + t.V);
            }
            throw new FormatException("表达式不完整");
        }

        var f = ParseExpr();
        if (Peek().Kind != TokKind.End)
            throw new FormatException("表达式有多余内容：" + Peek().V);
        return f;
    }

    public static bool TryCompile(string src, out Func<double, double>? fn, out string error)
    {
        try { fn = Compile(src); error = ""; return true; }
        catch (Exception ex) { fn = null; error = ex.Message; return false; }
    }

    /// <summary>扫描 + 二分求零点（忽略不连续跳变）。</summary>
    public static List<double> FindRoots(Func<double, double> f, double xMin, double xMax)
    {
        var roots = new List<double>();
        const int n = 800;
        double px = xMin, py = Safe(f, px);
        for (int i = 1; i <= n; i++)
        {
            double x = xMin + (xMax - xMin) * i / n;
            double y = Safe(f, x);
            if (double.IsFinite(py) && double.IsFinite(y))
            {
                if (py == 0) roots.Add(px);
                else if (py * y < 0 && Math.Abs(y - py) < 1e4)
                {
                    double a = px, b = x, fa = py;
                    for (int k = 0; k < 60; k++)
                    {
                        double m = (a + b) / 2, fm = Safe(f, m);
                        if (!double.IsFinite(fm)) break;
                        if (fa * fm <= 0) b = m; else { a = m; fa = fm; }
                    }
                    roots.Add((a + b) / 2);
                }
            }
            px = x; py = y;
        }
        var result = new List<double>();
        foreach (double r in roots)
            if (result.Count == 0 || Math.Abs(r - result[^1]) > (xMax - xMin) / 200)
                result.Add(r);
        return result;
    }

    private static double Safe(Func<double, double> f, double x)
    {
        try { return f(x); } catch { return double.NaN; }
    }
}
