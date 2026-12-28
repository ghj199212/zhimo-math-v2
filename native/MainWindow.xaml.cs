using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Threading;

namespace ZhimoMath;

public enum Tool { Ball, Fountain, Marker, Eraser, Lasso, Move, Text, Tape, Laser }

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

/// <summary>笔记库封面 base64 -> 图片。</summary>
public sealed class CoverConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s && s.Length > 0 ? MainWindow.ImageFromBase64(s) : null;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class MainWindow : Window
{
    private NoteData? _note;
    private int _pageIndex;
    private Tool _tool = Tool.Ball;
    private double _zoom = 1;
    private bool _teaching;
    private WindowState _prevState = WindowState.Maximized;
    private WindowStyle _prevStyle = WindowStyle.SingleBorderWindow;
    private bool _suppressTitle;
    private bool _suppressPageSelection;
    private bool _spaceDown;
    private string _libraryFilter = "all";   // all | fav | trash | folder:<名称>
    private bool _continuous;

    private readonly ObservableCollection<PageThumb> _thumbs = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private readonly DispatcherTimer _thumbTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };

    private PageData CurrentPage => _note!.Pages[_pageIndex];

    public MainWindow()
    {
        InitializeComponent();
        PageList.ItemsSource = _thumbs;
        InitSettings();
        BuildShapePanel();
        BuildInsertPanel();
        HookInkEvents();
        HookLongPress();
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _thumbTimer.Tick += (_, _) => { _thumbTimer.Stop(); UpdateThumb(_pageIndex); };
        _holdTimer.Tick += OnHoldTick;
        _holdTimer.Start();
        PreviewKeyDown += OnWindowKeyDown;
        PreviewKeyUp += OnWindowKeyUp;
        Closing += (_, _) => SaveNow();
        RefreshLibrary();
        SetTool(_settings.PenKind == "fountain" ? Tool.Fountain : Tool.Ball);
    }

    // ---------------- 笔记库 ----------------

    private void RefreshLibrary()
    {
        string filter = SearchBox.Text.Trim();
        var all = Store.ListMetas();
        BuildFolderPanel(all);
        var metas = all.Where(m =>
        {
            bool inView = _libraryFilter switch
            {
                "fav" => m.Favorite && !m.Trashed,
                "trash" => m.Trashed,
                _ when _libraryFilter.StartsWith("folder:") =>
                    !m.Trashed && m.Folder == _libraryFilter[7..],
                _ => !m.Trashed,
            };
            return inView && (filter.Length == 0 ||
                        m.Title.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }).ToList();
        NoteList.ItemsSource = metas;
        LibraryEmpty.Text = _libraryFilter == "trash" ? "回收站是空的" : "这里还没有笔记";
        LibraryEmpty.Visibility = metas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildFolderPanel(List<NoteMeta> all)
    {
        FolderPanel.Children.Clear();
        var folders = all.Where(m => !m.Trashed)
            .Select(m => m.Folder)
            .Concat(_settings.Folders)
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Distinct()
            .OrderBy(f => f)
            .ToList();
        if (!folders.Contains("我的讲义")) folders.Insert(0, "我的讲义");
        foreach (string folder in folders)
        {
            var btn = new System.Windows.Controls.Primitives.ToggleButton
            {
                Content = new TextBlock
                {
                    Text = folder, TextTrimming = TextTrimming.CharacterEllipsis,
                },
                Style = (Style)FindResource("FilterBtn"),
                IsChecked = _libraryFilter == "folder:" + folder,
                Tag = folder,
            };
            btn.Click += (_, _) => SetLibraryFilter("folder:" + folder);
            FolderPanel.Children.Add(btn);
        }
    }

    private void SetLibraryFilter(string filter)
    {
        _libraryFilter = filter;
        FilterAll.IsChecked = filter == "all";
        FilterFav.IsChecked = filter == "fav";
        FilterTrash.IsChecked = filter == "trash";
        RefreshLibrary();
    }

    private void OnFilterAll(object sender, RoutedEventArgs e) => SetLibraryFilter("all");
    private void OnFilterFav(object sender, RoutedEventArgs e) => SetLibraryFilter("fav");
    private void OnFilterTrash(object sender, RoutedEventArgs e) => SetLibraryFilter("trash");

    private void OnNewFolder(object sender, RoutedEventArgs e)
    {
        string? name = PromptDialog.Show(this, "新建文件夹", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (!_settings.Folders.Contains(name))
        {
            _settings.Folders.Add(name);
            _settings.Save();          // 空文件夹也持久化，立即显示
        }
        SetLibraryFilter("folder:" + name);
    }

    /// <summary>笔记库操作保存失败只提示，不让全局异常处理把应用关掉。</summary>
    private bool TrySaveNote(NoteData note)
    {
        try { Store.Save(note); return true; }
        catch (Exception ex)
        {
            MessageBox.Show($"保存失败：{ex.Message}", "知墨笔记",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void OnToggleFavorite(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NoteMeta meta }) return;
        var note = Store.Load(meta.Id);
        if (note == null) return;
        note.Favorite = !note.Favorite;
        TrySaveNote(note);
        RefreshLibrary();
    }

    private void OnMoveFolder(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NoteMeta meta }) return;
        string? name = PromptDialog.Show(this, "移动到文件夹（输入文件夹名）", meta.Folder);
        if (name == null) return;
        var note = Store.Load(meta.Id);
        if (note == null) return;
        note.Folder = name;
        if (!_settings.Folders.Contains(name))
        {
            _settings.Folders.Add(name);
            _settings.Save();
        }
        TrySaveNote(note);
        RefreshLibrary();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RefreshLibrary();

    private void OnNewNote(object sender, RoutedEventArgs e)
    {
        var note = new NoteData
        {
            Title = $"未命名笔记 {DateTime.Now:MM-dd HH:mm}",
            Folder = _libraryFilter.StartsWith("folder:") ? _libraryFilter[7..] : "我的讲义",
        };
        if (!TrySaveNote(note)) { RefreshLibrary(); return; }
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
            MessageBox.Show("这篇笔记读取失败，文件可能已损坏。", "知墨笔记",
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
        TrySaveNote(note);
        RefreshLibrary();
    }

    private void OnDeleteNote(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NoteMeta meta }) return;
        var note = Store.Load(meta.Id);
        if (note == null) return;
        if (meta.Trashed)
        {
            var result = MessageBox.Show(
                $"在回收站中删除「{meta.Title}」将彻底删除且不能恢复，确定吗？\n（点「否」则恢复到笔记库）",
                "知墨笔记", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes) Store.Delete(meta.Id);
            else if (result == MessageBoxResult.No)
            {
                note.Trashed = false;
                TrySaveNote(note);
            }
            else return;
        }
        else
        {
            note.Trashed = true;
            TrySaveNote(note);
        }
        RefreshLibrary();
    }

    // ---------------- 视图切换 / 授课 / 设置 ----------------

    private void OpenNote(NoteData note)
    {
        _continuous = false;
        ContScroll.Visibility = Visibility.Collapsed;
        PageScroll.Visibility = Visibility.Visible;
        _note = note;
        _selectedElements.Clear();
        SelectionBar.Visibility = Visibility.Collapsed;
        _suppressTitle = true;
        TitleBox.Text = note.Title;
        _suppressTitle = false;
        SaveStateText.Text = "";
        LibraryView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
        RebuildThumbs();
        LoadPage(Math.Clamp(note.CurrentPage, 0, note.Pages.Count - 1), syncPrevious: false);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            FitPage();
            if (_settings.PdfLayout == "连续显示") SetContinuous(true);
        }));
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
        TeachLabel.Text = "退出授课";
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
        SidebarColumn.Width = new GridLength(156);
        TeachLabel.Text = "开始授课";
        BtnTeach.Background = new SolidColorBrush(Color.FromRgb(0x19, 0xA4, 0x69));
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitPage));
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        BuildSettingsPanel();
        SettingsPopup.PlacementTarget = BtnSettings;
        SettingsPopup.IsOpen = true;
    }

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
            case Key.Delete: OnSelectionDelete(sender, e); e.Handled = true; break;
            case Key.PageDown:
                if (_pageIndex < _note.Pages.Count - 1) LoadPage(_pageIndex + 1);
                e.Handled = true;
                break;
            case Key.PageUp:
                if (_pageIndex > 0) LoadPage(_pageIndex - 1);
                e.Handled = true;
                break;
            case Key.B: SetTool(Tool.Ball); PersistToolSettings(); e.Handled = true; break;
            case Key.F: SetTool(Tool.Fountain); PersistToolSettings(); e.Handled = true; break;
            case Key.H: SetTool(Tool.Marker); e.Handled = true; break;
            case Key.E: SetTool(Tool.Eraser); e.Handled = true; break;
            case Key.L: SetTool(Tool.Lasso); e.Handled = true; break;
            case Key.V: SetTool(Tool.Move); e.Handled = true; break;
            case Key.T: SetTool(Tool.Text); e.Handled = true; break;
            case Key.G: SetTool(Tool.Tape); e.Handled = true; break;
            case Key.J: SetTool(Tool.Laser); e.Handled = true; break;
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
