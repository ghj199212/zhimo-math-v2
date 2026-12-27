using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhimoMath;

public enum Tool { Ball, Fountain, Marker, Eraser, Lasso, Move, Text }

/// <summary>页侧栏缩略图项。</summary>
public sealed class PageThumb : INotifyPropertyChanged
{
    private ImageSource? _thumb;
    public ImageSource? Thumb
    {
        get => _thumb;
        set { _thumb = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb))); }
    }
    public string Label { get; set; } = "";
    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow : Window
{
    private NoteData? _note;
    private int _pageIndex;
    private Tool _tool = Tool.Ball;
    private Color _color = Color.FromRgb(0x1C, 0x24, 0x36);
    private double _thickness = 3;
    private bool _eraserByStroke = true;
    private bool _correction = true;
    private double _zoom = 1;
    private bool _teaching;
    private WindowState _prevState = WindowState.Maximized;
    private WindowStyle _prevStyle = WindowStyle.SingleBorderWindow;
    private bool _suppressTitle;
    private bool _suppressPageSelection;
    private bool _spaceDown;

    private readonly ObservableCollection<PageThumb> _thumbs = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private readonly DispatcherTimer _thumbTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };

    private PageData CurrentPage => _note!.Pages[_pageIndex];

    public MainWindow()
    {
        InitializeComponent();
        PageList.ItemsSource = _thumbs;
        BuildColorPanel();
        BuildThicknessPanel();
        BuildShapePanel();
        HookInkEvents();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _thumbTimer.Tick += (_, _) => { _thumbTimer.Stop(); UpdateThumb(_pageIndex); };
        _holdTimer.Tick += OnHoldTick;
        _holdTimer.Start();
        PreviewKeyDown += OnWindowKeyDown;
        PreviewKeyUp += OnWindowKeyUp;
        Closing += (_, _) => SaveNow();
        RefreshLibrary();
        SetTool(Tool.Ball);
    }

    // ---------------- 笔记库 ----------------

    private void RefreshLibrary()
    {
        string filter = SearchBox.Text.Trim();
        var metas = Store.ListMetas()
            .Where(m => filter.Length == 0 ||
                        m.Title.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        NoteList.ItemsSource = metas;
        LibraryEmpty.Visibility = metas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RefreshLibrary();

    private void OnNewNote(object sender, RoutedEventArgs e)
    {
        var note = new NoteData
        {
            Title = $"未命名笔记 {DateTime.Now:MM-dd HH:mm}",
        };
        Store.Save(note);
        OpenNote(note);
    }

    private void OnNoteDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (NoteList.SelectedItem is NoteMeta meta) OpenMeta(meta);
    }

    private void OnOpenNote(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: NoteMeta meta }) OpenMeta(meta);
    }

    private void OpenMeta(NoteMeta meta)
    {
        var note = Store.Load(meta.Id);
        if (note == null)
        {
            MessageBox.Show("这篇笔记读取失败，文件可能已损坏。", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshLibrary();
            return;
        }
        if (note.Pages.Count == 0) note.Pages.Add(new PageData());
        OpenNote(note);
    }

    private void OnRenameNote(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NoteMeta meta }) return;
        string? name = PromptDialog.Show(this, "重命名笔记", meta.Title);
        if (name == null) return;
        var note = Store.Load(meta.Id);
        if (note == null) return;
        note.Title = name;
        Store.Save(note);
        RefreshLibrary();
    }

    private void OnDeleteNote(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NoteMeta meta }) return;
        var result = MessageBox.Show($"确定删除笔记「{meta.Title}」吗？删除后不能恢复。",
            "知墨数学", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;
        Store.Delete(meta.Id);
        RefreshLibrary();
    }

    // ---------------- 视图切换 / 授课 / 设置 ----------------

    private void OpenNote(NoteData note)
    {
        _note = note;
        _suppressTitle = true;
        TitleBox.Text = note.Title;
        _suppressTitle = false;
        SaveStateText.Text = "";
        LibraryView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
        RebuildThumbs();
        LoadPage(Math.Clamp(note.CurrentPage, 0, note.Pages.Count - 1), syncPrevious: false);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitPage));
    }

    private void OnBackToLibrary(object sender, RoutedEventArgs e)
    {
        SaveNow();
        if (_teaching) ExitTeach();
        _note = null;
        EditorView.Visibility = Visibility.Collapsed;
        LibraryView.Visibility = Visibility.Visible;
        RefreshLibrary();
    }

    private void OnTitleChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressTitle || _note == null) return;
        _note.Title = TitleBox.Text;
        ScheduleSave();
    }

    private void OnToggleTeach(object sender, RoutedEventArgs e)
    {
        if (_teaching) ExitTeach(); else EnterTeach();
    }

    private void EnterTeach()
    {
        _teaching = true;
        _prevState = WindowState;
        _prevStyle = WindowStyle;
        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.None;
        WindowState = WindowState.Maximized;
        TopBar.Visibility = Visibility.Collapsed;
        Sidebar.Visibility = Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(0);
        BtnTeach.Content = "退出授课";
        BtnTeach.Background = new SolidColorBrush(Color.FromRgb(0xED, 0x40, 0x49));
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitPage));
    }

    private void ExitTeach()
    {
        _teaching = false;
        WindowState = WindowState.Normal;
        WindowStyle = _prevStyle;
        WindowState = _prevState;
        TopBar.Visibility = Visibility.Visible;
        Sidebar.Visibility = Visibility.Visible;
        SidebarColumn.Width = new GridLength(150);
        BtnTeach.Content = "开始授课";
        BtnTeach.Background = new SolidColorBrush(Color.FromRgb(0x19, 0xA4, 0x69));
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        DataDirText.Text = "数据位置：" + Store.DataDir;
        SettingsPopup.PlacementTarget = BtnSettings;
        SettingsPopup.IsOpen = true;
    }

    private void OnCorrectionToggle(object sender, RoutedEventArgs e) =>
        _correction = ChkCorrection.IsChecked == true;

    private void OnOpenDataFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Store.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", Store.DataDir)
            {
                UseShellExecute = true,
            });
        }
        catch { /* 打开失败忽略 */ }
    }

    // ---------------- 键盘 ----------------

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        bool editingText = Keyboard.FocusedElement is TextBox;
        if (e.Key == Key.Escape)
        {
            if (editingText) { Keyboard.ClearFocus(); e.Handled = true; return; }
            if (_teaching) { ExitTeach(); e.Handled = true; return; }
            if (_note != null && _tool == Tool.Lasso) Ink.Select(new StrokeCollection());
            return;
        }
        if (editingText || _note == null) return;

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Space:
                _spaceDown = true;
                e.Handled = true;
                break;
            case Key.Z when ctrl && !shift: DoUndo(); e.Handled = true; break;
            case Key.Z when ctrl && shift: DoRedo(); e.Handled = true; break;
            case Key.Y when ctrl: DoRedo(); e.Handled = true; break;
            case Key.S when ctrl: SaveNow(); e.Handled = true; break;
            case Key.Delete: DeleteSelectedStrokes(); e.Handled = true; break;
            case Key.PageDown:
                if (_pageIndex < _note.Pages.Count - 1) LoadPage(_pageIndex + 1);
                e.Handled = true;
                break;
            case Key.PageUp:
                if (_pageIndex > 0) LoadPage(_pageIndex - 1);
                e.Handled = true;
                break;
            case Key.F5:
                OnToggleTeach(sender, e);
                e.Handled = true;
                break;
        }
    }

    private void OnWindowKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space) _spaceDown = false;
    }
}
