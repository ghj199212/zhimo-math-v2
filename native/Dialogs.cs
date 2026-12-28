using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ZhimoMath;

/// <summary>函数图像编辑对话框：表达式 + 坐标范围 + 零点标注开关，带实时校验。</summary>
public sealed class GraphDialog : Window
{
    private readonly TextBox _expr;
    private readonly TextBox _xMin, _xMax, _yMin, _yMax;
    private readonly CheckBox _roots;
    private readonly TextBlock _error;

    public string ExprText => _expr.Text.Trim();
    public double XMin => Parse(_xMin, -6);
    public double XMax => Parse(_xMax, 6);
    public double YMin => Parse(_yMin, -4);
    public double YMax => Parse(_yMax, 4);
    public bool ShowRoots => _roots.IsChecked == true;

    public GraphDialog(ElementData? existing)
    {
        Title = existing == null ? "插入函数图像" : "编辑函数图像";
        Width = 460;
        Height = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, sans-serif");

        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        panel.Children.Add(Label("函数表达式 y ="));
        _expr = new TextBox
        {
            Text = existing?.Expr ?? "x^2 - 2x - 3",
            FontSize = 17, Height = 40, Padding = new Thickness(10, 0, 10, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(_expr);
        panel.Children.Add(new TextBlock
        {
            Text = "支持 x^2、sin(x)、2^x、ln(x)、sqrt(x)、pi、e 与隐式乘法（如 2x）",
            FontSize = 11.5, Foreground = Brushes.Gray, Margin = new Thickness(0, 6, 0, 12),
        });

        var grid = new Grid();
        for (int i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        _xMin = RangeBox(existing?.XMin ?? -6);
        _xMax = RangeBox(existing?.XMax ?? 6);
        _yMin = RangeBox(existing?.YMin ?? -4);
        _yMax = RangeBox(existing?.YMax ?? 4);
        AddRange(grid, 0, "x 最小", _xMin);
        AddRange(grid, 1, "x 最大", _xMax);
        AddRange(grid, 2, "y 最小", _yMin);
        AddRange(grid, 3, "y 最大", _yMax);
        panel.Children.Add(grid);

        _roots = new CheckBox
        {
            Content = "标注零点",
            IsChecked = existing?.ShowRoots ?? true,
            FontSize = 13,
            Margin = new Thickness(0, 14, 0, 0),
        };
        panel.Children.Add(_roots);

        _error = new TextBlock
        {
            Foreground = Brushes.Red, FontSize = 12.5,
            Margin = new Thickness(0, 10, 0, 0), MinHeight = 18,
        };
        panel.Children.Add(_error);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
        };
        var cancel = new Button { Content = "取消", Width = 84, Height = 34, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button
        {
            Content = "确定", Width = 84, Height = 34, IsDefault = true,
            Background = new SolidColorBrush(Color.FromRgb(0x24, 0x64, 0xE9)),
            Foreground = Brushes.White, BorderThickness = new Thickness(0),
        };
        ok.Click += (_, _) =>
        {
            if (!Expr.TryCompile(ExprText, out _, out string err))
            {
                _error.Text = err;
                return;
            }
            if (XMax <= XMin || YMax <= YMin)
            {
                _error.Text = "坐标范围不正确：最大值要大于最小值";
                return;
            }
            DialogResult = true;
            Close();
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        Content = panel;

        _expr.TextChanged += (_, _) =>
            _error.Text = Expr.TryCompile(ExprText, out _, out string err) ? "" : err;
        Loaded += (_, _) => { _expr.Focus(); _expr.SelectAll(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 13, Margin = new Thickness(0, 0, 0, 6),
        Foreground = new SolidColorBrush(Color.FromRgb(0x1C, 0x24, 0x36)),
    };

    private static TextBox RangeBox(double value) => new()
    {
        Text = value.ToString("0.##", CultureInfo.InvariantCulture),
        FontSize = 14, Height = 34, Margin = new Thickness(0, 0, 8, 0),
        Padding = new Thickness(8, 0, 8, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    private static void AddRange(Grid grid, int col, string label, TextBox box)
    {
        var stack = new StackPanel();
        stack.Children.Add(Label(label));
        stack.Children.Add(box);
        Grid.SetColumn(stack, col);
        grid.Children.Add(stack);
    }

    private static double Parse(TextBox box, double fallback) =>
        double.TryParse(box.Text.Trim(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
            ? v : fallback;

    public static bool Show(Window owner, ElementData? existing, out GraphDialog dialog)
    {
        dialog = new GraphDialog(existing) { Owner = owner };
        return dialog.ShowDialog() == true;
    }
}
