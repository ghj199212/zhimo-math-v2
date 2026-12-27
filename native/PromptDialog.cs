using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhimoMath;

/// <summary>简单的单行输入对话框（重命名用），纯代码构建避免多一个 XAML 文件。</summary>
public sealed class PromptDialog : Window
{
    private readonly TextBox _box;

    public string Value => _box.Text.Trim();

    public PromptDialog(string title, string initial)
    {
        Title = title;
        Width = 380;
        Height = 160;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        _box = new TextBox { Text = initial, FontSize = 15, Margin = new Thickness(16, 16, 16, 8) };
        _box.SelectAll();

        var ok = new Button { Content = "确定", Width = 84, Height = 32, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "取消", Width = 84, Height = 32, IsCancel = true };
        ok.Click += (_, _) => { DialogResult = true; Close(); };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 4, 16, 16),
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new StackPanel();
        panel.Children.Add(_box);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => _box.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { DialogResult = true; Close(); }
        };
    }

    public static string? Show(Window owner, string title, string initial)
    {
        var dlg = new PromptDialog(title, initial) { Owner = owner };
        return dlg.ShowDialog() == true && dlg.Value.Length > 0 ? dlg.Value : null;
    }
}
