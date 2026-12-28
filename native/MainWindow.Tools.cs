using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace ZhimoMath;

/// <summary>工具：笔/荧光/橡皮/套索/移动/文本、颜色粗细、图形插入、停顿修正、撤销重做、元素编辑。</summary>
public partial class MainWindow
{
    private static readonly string[] Palette =
        { "#1C2436", "#2464E9", "#ED4049", "#19A469", "#F49A23", "#9659E8", "#FFDB30", "#FFFFFF" };
    private static readonly double[] ThicknessSteps = { 1, 2, 3, 4, 6, 8, 10 };

    // ---------------- 工具切换 ----------------

    private void SetTool(Tool tool)
    {
        _tool = tool;
        ToolBall.IsChecked = tool == Tool.Ball;
        ToolFountain.IsChecked = tool == Tool.Fountain;
        ToolMarker.IsChecked = tool == Tool.Marker;
        ToolEraser.IsChecked = tool == Tool.Eraser;
        ToolLasso.IsChecked = tool == Tool.Lasso;
        ToolMove.IsChecked = tool == Tool.Move;
        ToolTape.IsChecked = tool == Tool.Tape;
        ToolLaser.IsChecked = tool == Tool.Laser;

        bool inkOnTop = tool is Tool.Ball or Tool.Fountain or Tool.Marker
                              or Tool.Eraser or Tool.Lasso;
        Ink.IsHitTestVisible = inkOnTop;
        Ink.EditingMode = tool switch
        {
            Tool.Ball or Tool.Fountain or Tool.Marker => InkCanvasEditingMode.Ink,
            Tool.Eraser => _eraserByStroke
                ? InkCanvasEditingMode.EraseByStroke
                : InkCanvasEditingMode.EraseByPoint,
            Tool.Lasso => InkCanvasEditingMode.Select,
            _ => InkCanvasEditingMode.None,
        };
        if (tool == Tool.Eraser)
            Ink.EraserShape = new EllipseStylusShape(30, 30);
        ApplyPen();
        if (_continuous) ApplyToolToContinuous();
    }

    private DrawingAttributes CurrentPenAttrs()
    {
        var attrs = new DrawingAttributes
        {
            Color = _color,
            FitToCurve = true,
        };
        switch (_tool)
        {
            case Tool.Marker:
                attrs.IsHighlighter = true;
                attrs.StylusTip = StylusTip.Rectangle;
                attrs.Width = attrs.Height = _thickness * 6;
                attrs.IgnorePressure = true;
                break;
            case Tool.Fountain:
                attrs.StylusTip = StylusTip.Ellipse;
                attrs.Width = attrs.Height = _thickness * 1.7;
                attrs.IgnorePressure = false;      // 压感
                break;
            default:                                // 圆珠笔：固定粗细
                attrs.StylusTip = StylusTip.Ellipse;
                attrs.Width = attrs.Height = _thickness;
                attrs.IgnorePressure = true;
                break;
        }
        return attrs;
    }

    private void ApplyPen()
    {
        Ink.DefaultDrawingAttributes = CurrentPenAttrs();
        ColorDot.Fill = new SolidColorBrush(_color);
        ThicknessLabel.Text = $"粗细 {_thickness:0}";
    }

    private void OnToolBall(object sender, RoutedEventArgs e) => SetTool(Tool.Ball);
    private void OnToolFountain(object sender, RoutedEventArgs e) => SetTool(Tool.Fountain);
    private void OnToolMarker(object sender, RoutedEventArgs e) => SetTool(Tool.Marker);
    private void OnToolLasso(object sender, RoutedEventArgs e) => SetTool(Tool.Lasso);
    private void OnToolMove(object sender, RoutedEventArgs e) => SetTool(Tool.Move);
    private void OnToolText(object sender, RoutedEventArgs e) => SetTool(Tool.Text);
    private void OnToolTape(object sender, RoutedEventArgs e) => SetTool(Tool.Tape);
    private void OnToolLaser(object sender, RoutedEventArgs e) => SetTool(Tool.Laser);

    private void OnToolEraser(object sender, RoutedEventArgs e)
    {
        if (_tool == Tool.Eraser)
        {
            ToolEraser.IsChecked = true;   // ToggleButton 已自动取消勾选，恢复
            EraserPopup.PlacementTarget = ToolEraser;
            EraserPopup.IsOpen = true;
        }
        else SetTool(Tool.Eraser);
    }

    private void OnEraserMode(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string mode })
            _eraserByStroke = mode == "stroke";
        EraserPopup.IsOpen = false;
        SetTool(Tool.Eraser);
    }

    // ---------------- 颜色 / 粗细 / 图形面板 ----------------

    private void BuildColorPanel()
    {
        foreach (string hex in Palette)
        {
            var color = ParseColor(hex);
            var btn = new Button
            {
                Width = 40, Height = 40, Margin = new Thickness(2),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand, Tag = hex,
                Content = new Ellipse
                {
                    Width = 30, Height = 30,
                    Fill = new SolidColorBrush(color),
                    Stroke = new SolidColorBrush(Color.FromRgb(0xC9, 0xD4, 0xE6)),
                    StrokeThickness = 1,
                },
            };
            btn.Click += (_, _) =>
            {
                _color = color;
                ApplyPen();
                ColorPopup.IsOpen = false;
            };
            ColorPanel.Children.Add(btn);
        }
    }

    private void BuildThicknessPanel()
    {
        foreach (double step in ThicknessSteps)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = step.ToString("0"), Width = 28, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(new Border
            {
                Width = 90, Height = step, Background = Brushes.Black,
                CornerRadius = new CornerRadius(step / 2),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var btn = new Button
            {
                Content = row, Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            };
            double captured = step;
            btn.Click += (_, _) =>
            {
                _thickness = captured;
                ApplyPen();
                ThicknessPopup.IsOpen = false;
            };
            ThicknessPanel.Children.Add(btn);
        }
    }

    private void BuildShapePanel()
    {
        foreach (var (kind, label) in Shapes.All)
        {
            var btn = new Button
            {
                Content = label, Width = 82, Height = 38, Margin = new Thickness(3),
                FontSize = 13, Cursor = Cursors.Hand,
            };
            string captured = kind;
            btn.Click += (_, _) =>
            {
                InsertPopup.IsOpen = false;
                InsertShape(captured);
            };
            ShapePanel.Children.Add(btn);
        }
    }

    private void BuildInsertPanel()
    {
        foreach (var (label, action) in new (string, Action)[]
        {
            ("函数图像", InsertGraph),
            ("文本框", () => SetTool(Tool.Text)),
            ("图片", () => OnInsertImage(this, new RoutedEventArgs())),
            ("截图", InsertScreenshot),
        })
        {
            var btn = new Button
            {
                Content = label, Width = 68, Height = 44, Margin = new Thickness(3),
                FontSize = 13, Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xF8)),
                BorderThickness = new Thickness(0),
            };
            var captured = action;
            btn.Click += (_, _) => { InsertPopup.IsOpen = false; captured(); };
            InsertPanel.Children.Add(btn);
        }
    }

    private void OnInsertMenu(object sender, RoutedEventArgs e)
    {
        InsertPopup.PlacementTarget = BtnInsert;
        InsertPopup.IsOpen = true;
    }

    /// <summary>插入函数图像元素（可双击编辑表达式）。</summary>
    private void InsertGraph()
    {
        if (_note == null) return;
        if (!GraphDialog.Show(this, null, out var dlg)) return;
        PushUndo();
        var page = CurrentPage;
        double w = Math.Min(620, page.Width * 0.62);
        double h = Math.Min(460, page.Height * 0.68);
        CurrentPage.Elements.Add(new ElementData
        {
            Kind = "graph",
            X = (page.Width - w) / 2,
            Y = (page.Height - h) / 2,
            W = w, H = h,
            Expr = dlg.ExprText,
            XMin = dlg.XMin, XMax = dlg.XMax, YMin = dlg.YMin, YMax = dlg.YMax,
            ShowRoots = dlg.ShowRoots,
            Color = $"#{_color.R:X2}{_color.G:X2}{_color.B:X2}",
        });
        RebuildElements();
        SetTool(Tool.Move);
        ScheduleSave();
    }

    private void EditGraph(ElementData el)
    {
        if (!GraphDialog.Show(this, el, out var dlg)) return;
        PushUndo();
        el.Expr = dlg.ExprText;
        el.XMin = dlg.XMin; el.XMax = dlg.XMax;
        el.YMin = dlg.YMin; el.YMax = dlg.YMax;
        el.ShowRoots = dlg.ShowRoots;
        RebuildElements();
        ScheduleSave();
    }

    /// <summary>截图插入：隐藏本窗口抓屏，框选后插入本页/新页/剪贴板。</summary>
    private async void InsertScreenshot()
    {
        if (_note == null) return;
        bool wasTeaching = _teaching;
        Hide();
        await System.Threading.Tasks.Task.Delay(350);
        Screenshot.Selection? selection = null;
        try
        {
            var shot = Screenshot.CaptureScreen(out _, out _);
            Show();
            Activate();
            selection = Screenshot.PickRegion(this, shot);
        }
        catch (Exception ex)
        {
            Show();
            MessageBox.Show($"截图失败：{ex.Message}", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (selection == null) return;
        if (selection.Where == Screenshot.Choice.Clipboard)
        {
            try { Clipboard.SetImage(selection.Image); }
            catch { MessageBox.Show("复制到剪贴板失败。", "知墨数学"); }
            return;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(selection.Image));
        string base64;
        using (var ms = new MemoryStream())
        {
            encoder.Save(ms);
            base64 = Convert.ToBase64String(ms.ToArray());
        }
        PushUndo();
        if (selection.Where == Screenshot.Choice.NewPage)
        {
            SyncCurrentPageToData();
            var cur = CurrentPage;
            _note.Pages.Insert(_pageIndex + 1, new PageData
            {
                Width = cur.Width, Height = cur.Height, Paper = cur.Paper,
            });
            RebuildThumbs();
            LoadPage(_pageIndex + 1, syncPrevious: false);
        }
        var page = CurrentPage;
        double w = Math.Min(page.Width * 0.85, selection.Image.PixelWidth);
        double h = w * selection.Image.PixelHeight / Math.Max(1, selection.Image.PixelWidth);
        if (h > page.Height * 0.85)
        {
            h = page.Height * 0.85;
            w = h * selection.Image.PixelWidth / Math.Max(1, selection.Image.PixelHeight);
        }
        CurrentPage.Elements.Add(new ElementData
        {
            Kind = "image",
            X = (page.Width - w) / 2,
            Y = (page.Height - h) / 2,
            W = w, H = h,
            ImageBase64 = base64,
        });
        RebuildElements();
        SetTool(Tool.Move);
        ScheduleSave();
        _ = wasTeaching;
    }

    /// <summary>旋转套索选中的笔迹 15°。</summary>
    private void OnRotateSelected(object sender, RoutedEventArgs e)
    {
        var selected = Ink.GetSelectedStrokes();
        if (selected.Count == 0)
        {
            MessageBox.Show("先用套索圈选笔迹，再点旋转。", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        PushUndo();
        var bounds = selected.GetBounds();
        var center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var matrix = new Matrix();
        matrix.RotateAt(15, center.X, center.Y);
        foreach (var stroke in selected) stroke.Transform(matrix, false);
        ScheduleSave();
    }

    private void OnColorMenu(object sender, RoutedEventArgs e)
    {
        ColorPopup.PlacementTarget = BtnColor;
        ColorPopup.IsOpen = true;
    }

    private void OnThicknessMenu(object sender, RoutedEventArgs e)
    {
        ThicknessPopup.PlacementTarget = BtnThickness;
        ThicknessPopup.IsOpen = true;
    }



    private void InsertShape(string kind)
    {
        if (_note == null) return;
        PushUndo();
        var page = CurrentPage;
        double w = Math.Min(440, page.Width * 0.45);
        double h = Math.Min(330, page.Height * 0.45);
        if (kind == "point") { w = h = 60; }
        if (kind is "line" or "arrow") h = 60;
        if (kind is "axes" or "grid") { w = Math.Min(560, page.Width * 0.55); h = Math.Min(420, page.Height * 0.6); }
        double x = (page.Width - w) / 2, y = (page.Height - h) / 2;

        var pen = new DrawingAttributes
        {
            Color = _color,
            Width = Math.Max(2, _thickness),
            Height = Math.Max(2, _thickness),
            IgnorePressure = true,
            FitToCurve = false,
        };
        var strokes = Shapes.Build(kind, x, y, w, h, pen);
        foreach (var s in strokes) Ink.Strokes.Add(s);
        SetTool(Tool.Lasso);
        Ink.Select(strokes);          // 插入后直接选中，可拖动/缩放
        ScheduleSave();
    }

    // ---------------- 撤销 / 重做（页面快照） ----------------

    private sealed class PageSnapshot
    {
        public string Isf = "";
        public List<ElementData> Elements = new();
    }

    private readonly List<PageSnapshot> _undo = new();
    private readonly List<PageSnapshot> _redo = new();

    private PageSnapshot CaptureSnapshot()
    {
        SyncElementsFromCanvas();
        return new PageSnapshot
        {
            Isf = InkCodec.ToBase64(Ink.Strokes),
            Elements = CurrentPage.Elements.Select(el => el.Clone()).ToList(),
        };
    }

    private void PushUndo()
    {
        if (_note == null) return;
        var snap = CaptureSnapshot();
        if (_undo.Count > 0)
        {
            var top = _undo[^1];
            if (top.Isf == snap.Isf &&
                JsonSerializer.Serialize(top.Elements) == JsonSerializer.Serialize(snap.Elements))
                return;               // 与栈顶相同（误点）不入栈
        }
        _undo.Add(snap);
        if (_undo.Count > 50) _undo.RemoveAt(0);
        _redo.Clear();
        UpdateUndoButtons();
    }

    private void RestoreSnapshot(PageSnapshot snap)
    {
        Ink.Strokes = InkCodec.FromBase64(snap.Isf);
        CurrentPage.Elements = snap.Elements.Select(el => el.Clone()).ToList();
        RebuildElements();
        ScheduleSave();
    }

    private void DoUndo()
    {
        if (_note == null || _undo.Count == 0) return;
        _redo.Add(CaptureSnapshot());
        var snap = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        RestoreSnapshot(snap);
        UpdateUndoButtons();
    }

    private void DoRedo()
    {
        if (_note == null || _redo.Count == 0) return;
        _undo.Add(CaptureSnapshot());
        var snap = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        RestoreSnapshot(snap);
        UpdateUndoButtons();
    }

    private void ClearUndoRedo()
    {
        _undo.Clear();
        _redo.Clear();
        UpdateUndoButtons();
    }

    private void UpdateUndoButtons()
    {
        BtnUndo.IsEnabled = _undo.Count > 0;
        BtnRedo.IsEnabled = _redo.Count > 0;
    }

    private void OnUndo(object sender, RoutedEventArgs e) => DoUndo();
    private void OnRedo(object sender, RoutedEventArgs e) => DoRedo();

    private void DeleteSelectedStrokes()
    {
        var selected = Ink.GetSelectedStrokes();
        if (selected.Count == 0) return;
        PushUndo();
        Ink.Strokes.Remove(selected);
        ScheduleSave();
    }

    // ---------------- InkCanvas 事件与停顿修正 ----------------

    private bool _strokeActive;
    private readonly List<Point> _strokePoints = new();
    private Point _anchor;
    private DateTime _anchorTime;
    private bool _holdAttempted;
    private bool _holdFired;
    private Point _holdPoint;
    private StrokeCollection? _holdReplacement;
    private bool _suppressNextStroke;

    private void HookInkEvents()
    {
        Ink.StrokeCollected += OnStrokeCollected;
        Ink.StrokeErased += (_, _) => ScheduleSave();
        Ink.PreviewStylusDown += (_, e) => OnInkDown(e.GetPosition(Ink));
        Ink.PreviewStylusMove += (_, e) => OnInkMove(e.GetPosition(Ink));
        Ink.PreviewStylusUp += (_, _) => OnInkUp();
        Ink.PreviewMouseDown += (_, e) =>
        {
            if (e.StylusDevice == null && e.ChangedButton == MouseButton.Left)
                OnInkDown(e.GetPosition(Ink));
        };
        Ink.PreviewMouseMove += (_, e) =>
        {
            if (e.StylusDevice == null && e.LeftButton == MouseButtonState.Pressed)
                OnInkMove(e.GetPosition(Ink));
        };
        Ink.PreviewMouseUp += (_, e) =>
        {
            if (e.StylusDevice == null) OnInkUp();
        };
        ElementCanvas.MouseLeftButtonDown += OnElementCanvasClick;
        ElementCanvas.MouseMove += OnElementCanvasMove;
        ElementCanvas.MouseLeftButtonUp += OnElementCanvasUp;
        PageGrid.PreviewMouseDown += OnLaserDown;
        PageGrid.PreviewMouseMove += OnLaserMove;
        PageGrid.PreviewMouseUp += (_, _) => OnLaserUp();
        PageGrid.PreviewStylusDown += (_, e) => OnLaserDown(e.GetPosition(PageGrid));
        PageGrid.PreviewStylusMove += (_, e) => OnLaserMove(e.GetPosition(PageGrid));
        PageGrid.PreviewStylusUp += (_, _) => OnLaserUp();
    }

    private bool IsPenTool => _tool is Tool.Ball or Tool.Fountain;

    private void OnInkDown(Point pos)
    {
        if (_note == null) return;
        if (_tool is Tool.Ball or Tool.Fountain or Tool.Marker
                  or Tool.Eraser or Tool.Lasso)
            PushUndo();
        // 上一笔停顿修正后若 collected 未触发，清掉抑制标记，避免误伤下一笔
        _suppressNextStroke = false;
        _holdReplacement = null;
        _holdFired = false;
        _holdAttempted = false;
        _strokeActive = IsPenTool;
        _strokePoints.Clear();
        _strokePoints.Add(pos);
        _anchor = pos;
        _anchorTime = DateTime.Now;
    }

    private void OnInkMove(Point pos)
    {
        if (!_strokeActive) return;
        _strokePoints.Add(pos);
        if (_holdFired)
        {
            // 修正后又继续画：撤销修正，恢复原始笔迹
            if (Distance(pos, _holdPoint) > 14 && _holdReplacement != null)
            {
                Ink.Strokes.Remove(_holdReplacement);
                _holdReplacement = null;
                _holdFired = false;
                _suppressNextStroke = false;
                _holdAttempted = true;   // 本笔不再重试
                _anchor = pos;
                _anchorTime = DateTime.Now;
            }
            return;
        }
        if (Distance(pos, _anchor) > 8)
        {
            _anchor = pos;
            _anchorTime = DateTime.Now;
            _holdAttempted = false;
        }
    }

    private void OnInkUp()
    {
        _strokeActive = false;
        if (_tool is Tool.Eraser or Tool.Lasso) ScheduleSave();
    }

    private void OnStrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        if (_suppressNextStroke)
        {
            // 停顿修正已插入规整图形，丢弃原始手绘笔迹
            Ink.Strokes.Remove(e.Stroke);
            _suppressNextStroke = false;
            _holdReplacement = null;
            _holdFired = false;
        }
        ScheduleSave();
    }

    private void OnHoldTick(object? sender, EventArgs e)
    {
        if (!_strokeActive || !_correction || !IsPenTool) return;
        if (_holdFired || _holdAttempted) return;
        if (_strokePoints.Count < 8) return;
        if ((DateTime.Now - _anchorTime).TotalMilliseconds < 500) return;

        _holdAttempted = true;
        var pen = new DrawingAttributes
        {
            Color = _color,
            Width = Math.Max(2, _thickness),
            Height = Math.Max(2, _thickness),
            IgnorePressure = true,
        };
        var replacement = Recognizer.Recognize(_strokePoints, pen);
        if (replacement == null) return;      // 识别不出：保留原始笔迹
        foreach (var s in replacement) Ink.Strokes.Add(s);
        _holdReplacement = replacement;
        _holdFired = true;
        _holdPoint = _anchor;
        _suppressNextStroke = true;
    }

    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // ---------------- 文本 / 图片元素 ----------------

    private void RebuildElements()
    {
        ElementCanvas.Children.Clear();
        if (_note == null) return;
        foreach (var el in CurrentPage.Elements)
        {
            var control = CreateElementControl(el);
            if (control != null) ElementCanvas.Children.Add(control);
        }
    }

    private FrameworkElement? CreateElementControl(ElementData el)
    {
        FrameworkElement control;
        if (el.Kind == "graph")
        {
            control = new GraphView(el) { Width = el.W, Height = el.H };
        }
        else if (el.Kind == "tape")
        {
            control = BuildTapeVisual(el);
        }
        else if (el.Kind == "image")
        {
            var bmp = ImageFromBase64(el.ImageBase64);
            if (bmp == null) return null;
            control = new Image
            {
                Source = bmp, Width = el.W, Height = el.H, Stretch = Stretch.Fill,
            };
        }
        else
        {
            var box = new TextBox
            {
                Text = el.Text,
                FontSize = el.FontSize,
                Foreground = new SolidColorBrush(ParseColor(el.Color)),
                Background = Brushes.Transparent,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xC9, 0xD4, 0xE6)),
                BorderThickness = new Thickness(1),
                Width = el.W, Height = el.H,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                IsReadOnly = true,
                Padding = new Thickness(6),
            };
            box.LostFocus += (_, _) =>
            {
                box.IsReadOnly = true;
                el.Text = box.Text;
                if (string.IsNullOrWhiteSpace(el.Text))
                {
                    CurrentPage.Elements.Remove(el);
                    RebuildElements();
                }
                ScheduleSave();
            };
            box.TextChanged += (_, _) => { el.Text = box.Text; };
            control = box;
        }
        if (el.Rotation != 0)
            control.RenderTransform = new RotateTransform(el.Rotation, el.W / 2, el.H / 2);
        control.Tag = el;
        Canvas.SetLeft(control, el.X);
        Canvas.SetTop(control, el.Y);
        AttachElementHandlers(control, el);
        control.ContextMenu = BuildElementMenu(el);
        return control;
    }

    private ContextMenu BuildElementMenu(ElementData el)
    {
        var menu = new ContextMenu();
        if (el.Kind == "text")
        {
            var bigger = new MenuItem { Header = "字号加大" };
            bigger.Click += (_, _) => { PushUndo(); el.FontSize += 4; RebuildElements(); ScheduleSave(); };
            var smaller = new MenuItem { Header = "字号减小" };
            smaller.Click += (_, _) =>
            {
                PushUndo();
                el.FontSize = Math.Max(12, el.FontSize - 4);
                RebuildElements();
                ScheduleSave();
            };
            menu.Items.Add(bigger);
            menu.Items.Add(smaller);
        }
        if (el.Kind == "graph")
        {
            var edit = new MenuItem { Header = "编辑表达式" };
            edit.Click += (_, _) => EditGraph(el);
            menu.Items.Add(edit);
        }
        if (el.Kind == "tape")
        {
            var toggle = new MenuItem { Header = el.TapeHidden ? "揭开胶带" : "盖上胶带" };
            toggle.Click += (_, _) =>
            {
                el.TapeHidden = !el.TapeHidden;
                RebuildElements();
                ScheduleSave();
            };
            menu.Items.Add(toggle);
        }
        var rotate = new MenuItem { Header = "旋转 15°" };
        rotate.Click += (_, _) =>
        {
            PushUndo();
            el.Rotation = (el.Rotation + 15) % 360;
            RebuildElements();
            ScheduleSave();
        };
        menu.Items.Add(rotate);
        var delete = new MenuItem { Header = "删除" };
        delete.Click += (_, _) =>
        {
            PushUndo();
            CurrentPage.Elements.Remove(el);
            RebuildElements();
            ScheduleSave();
        };
        menu.Items.Add(delete);
        return menu;
    }

    private void SyncElementsFromCanvas()
    {
        if (_note == null) return;
        foreach (var child in ElementCanvas.Children)
        {
            if (child is not FrameworkElement fe || fe.Tag is not ElementData el) continue;
            el.X = Canvas.GetLeft(fe);
            el.Y = Canvas.GetTop(fe);
            if (!double.IsNaN(fe.Width)) el.W = fe.Width;
            if (!double.IsNaN(fe.Height)) el.H = fe.Height;
            if (fe is TextBox box) el.Text = box.Text;
        }
    }

    // 元素拖动 / 缩放（移动、文本工具下）
    private FrameworkElement? _dragElement;
    private ElementData? _dragData;
    private Point _dragStart;
    private double _dragOrigX, _dragOrigY, _dragOrigW, _dragOrigH;
    private bool _dragResize;
    private bool _dragMoved;

    private void AttachElementHandlers(FrameworkElement control, ElementData el)
    {
        control.MouseLeftButtonDown += (_, e) =>
        {
            if (el.Kind == "tape" && _tool is Tool.Move or Tool.Tape or Tool.Ball
                    or Tool.Fountain or Tool.Marker)
            {
                // 胶带点击显隐（授课遮答案）；拖动仍走移动工具逻辑
                if (_tool != Tool.Move)
                {
                    el.TapeHidden = !el.TapeHidden;
                    RebuildElements();
                    ScheduleSave();
                    e.Handled = true;
                    return;
                }
            }
            if (_tool is not (Tool.Move or Tool.Text)) return;
            if (control is TextBox { IsReadOnly: false }) return;   // 编辑中不拖动
            var pos = e.GetPosition(ElementCanvas);
            _dragElement = control;
            _dragData = el;
            _dragStart = pos;
            _dragOrigX = el.X; _dragOrigY = el.Y;
            _dragOrigW = el.W; _dragOrigH = el.H;
            _dragMoved = false;
            // 右下角 28px 区域为缩放手柄
            _dragResize = pos.X > el.X + el.W - 28 && pos.Y > el.Y + el.H - 28;
            control.CaptureMouse();
            e.Handled = true;
        };
        control.MouseMove += (_, e) =>
        {
            if (_dragElement != control || _dragData == null) return;
            var pos = e.GetPosition(ElementCanvas);
            double dx = pos.X - _dragStart.X, dy = pos.Y - _dragStart.Y;
            if (!_dragMoved && Math.Abs(dx) + Math.Abs(dy) > 4)
            {
                _dragMoved = true;
                PushUndo();
            }
            if (!_dragMoved) return;
            if (_dragResize)
            {
                _dragData.W = Math.Max(60, _dragOrigW + dx);
                _dragData.H = Math.Max(36, _dragOrigH + dy);
                control.Width = _dragData.W;
                control.Height = _dragData.H;
            }
            else
            {
                _dragData.X = _dragOrigX + dx;
                _dragData.Y = _dragOrigY + dy;
                Canvas.SetLeft(control, _dragData.X);
                Canvas.SetTop(control, _dragData.Y);
            }
            e.Handled = true;
        };
        control.MouseLeftButtonUp += (_, e) =>
        {
            if (_dragElement != control) return;
            control.ReleaseMouseCapture();
            bool wasDrag = _dragMoved;
            _dragElement = null;
            _dragData = null;
            if (wasDrag) ScheduleSave();
            e.Handled = true;
        };
        control.PreviewMouseDown += (_, e) =>
        {
            if (e.ClickCount == 2 && el.Kind == "graph")
            {
                EditGraph(el);
                e.Handled = true;
                return;
            }
            if (e.ClickCount == 2 && control is TextBox box && _tool is Tool.Move or Tool.Text)
            {
                box.IsReadOnly = false;
                box.Focus();
                box.SelectAll();
                e.Handled = true;
            }
        };
    }

    private void OnElementCanvasClick(object sender, MouseButtonEventArgs e)
    {
        if (_note == null) return;
        if (_tool == Tool.Tape)
        {
            if (e.OriginalSource != ElementCanvas) return;
            _tapeStart = e.GetPosition(ElementCanvas);
            _tapePreview = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(160, _color.R, _color.G, _color.B)),
                CornerRadius = new CornerRadius(6),
                Width = 0, Height = 0,
            };
            Canvas.SetLeft(_tapePreview, _tapeStart.Value.X);
            Canvas.SetTop(_tapePreview, _tapeStart.Value.Y);
            ElementCanvas.Children.Add(_tapePreview);
            ElementCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }
        if (_tool != Tool.Text) return;
        if (e.OriginalSource != ElementCanvas) return;   // 点在已有元素上不新建
        PushUndo();
        var pos = e.GetPosition(ElementCanvas);
        var el = new ElementData
        {
            Kind = "text",
            X = pos.X, Y = pos.Y, W = 340, H = 90,
            FontSize = 28,
            Color = $"#{_color.R:X2}{_color.G:X2}{_color.B:X2}",
        };
        CurrentPage.Elements.Add(el);
        RebuildElements();
        // 新建后直接进入编辑
        foreach (var child in ElementCanvas.Children)
        {
            if (child is TextBox box && box.Tag == el)
            {
                box.IsReadOnly = false;
                box.Focus();
                break;
            }
        }
        ScheduleSave();
    }

    private void OnInsertImage(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        var dlg = new OpenFileDialog
        {
            Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
            Title = "插入图片",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(dlg.FileName);
            bmp.EndInit();
            bmp.Freeze();

            // 过大图片缩小到宽 1600 以内再存，避免笔记文件膨胀
            BitmapSource source = bmp;
            if (bmp.PixelWidth > 1600)
            {
                double scale = 1600.0 / bmp.PixelWidth;
                source = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
            }
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            string base64;
            using (var ms = new MemoryStream())
            {
                encoder.Save(ms);
                base64 = Convert.ToBase64String(ms.ToArray());
            }

            var page = CurrentPage;
            double w = Math.Min(page.Width * 0.6, source.PixelWidth);
            double h = w * source.PixelHeight / Math.Max(1, source.PixelWidth);
            if (h > page.Height * 0.7)
            {
                h = page.Height * 0.7;
                w = h * source.PixelWidth / Math.Max(1, source.PixelHeight);
            }
            PushUndo();
            CurrentPage.Elements.Add(new ElementData
            {
                Kind = "image",
                X = (page.Width - w) / 2,
                Y = (page.Height - h) / 2,
                W = w, H = h,
                ImageBase64 = base64,
            });
            RebuildElements();
            SetTool(Tool.Move);
            ScheduleSave();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"插入图片失败：{ex.Message}", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------------- 遮挡胶带（拖出创建） ----------------

    private Point? _tapeStart;
    private Border? _tapePreview;

    private void OnElementCanvasMove(object sender, MouseEventArgs e)
    {
        if (_tapeStart == null || _tapePreview == null) return;
        var pos = e.GetPosition(ElementCanvas);
        double x = Math.Min(_tapeStart.Value.X, pos.X);
        double y = Math.Min(_tapeStart.Value.Y, pos.Y);
        Canvas.SetLeft(_tapePreview, x);
        Canvas.SetTop(_tapePreview, y);
        _tapePreview.Width = Math.Abs(pos.X - _tapeStart.Value.X);
        _tapePreview.Height = Math.Abs(pos.Y - _tapeStart.Value.Y);
    }

    private void OnElementCanvasUp(object sender, MouseButtonEventArgs e)
    {
        if (_tapeStart == null || _tapePreview == null) return;
        ElementCanvas.ReleaseMouseCapture();
        double x = Canvas.GetLeft(_tapePreview), y = Canvas.GetTop(_tapePreview);
        double w = _tapePreview.Width, h = _tapePreview.Height;
        ElementCanvas.Children.Remove(_tapePreview);
        _tapePreview = null;
        _tapeStart = null;
        if (w < 40 || h < 24) return;
        PushUndo();
        CurrentPage.Elements.Add(new ElementData
        {
            Kind = "tape",
            X = x, Y = y, W = w, H = h,
            TapeHidden = true,
            Color = $"#{_color.R:X2}{_color.G:X2}{_color.B:X2}",
        });
        RebuildElements();
        ScheduleSave();
    }

    // ---------------- 激光笔（临时轨迹，松手渐隐，不保存） ----------------

    private Polyline? _laserLine;
    private readonly List<Polyline> _laserFading = new();
    private System.Windows.Threading.DispatcherTimer? _laserTimer;

    private void OnLaserDown(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice != null) return;   // 触控笔走 Stylus 路径
        OnLaserDown(e.GetPosition(PageGrid));
    }

    private void OnLaserMove(object sender, MouseEventArgs e)
    {
        if (e.StylusDevice != null) return;
        if (e.LeftButton == MouseButtonState.Pressed) OnLaserMove(e.GetPosition(PageGrid));
    }

    private void OnLaserDown(Point pos)
    {
        if (_note == null || _tool != Tool.Laser) return;
        _laserLine = new Polyline
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0xED, 0x40, 0x49)),
            StrokeThickness = 4,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Opacity = 0.95,
        };
        _laserLine.Points.Add(pos);
        LaserCanvas.Children.Add(_laserLine);
    }

    private void OnLaserMove(Point pos)
    {
        if (_tool != Tool.Laser || _laserLine == null) return;
        _laserLine.Points.Add(pos);
    }

    private void OnLaserUp()
    {
        if (_laserLine == null) return;
        _laserFading.Add(_laserLine);
        _laserLine = null;
        _laserTimer ??= new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _laserTimer.Tick -= OnLaserFadeTick;
        _laserTimer.Tick += OnLaserFadeTick;
        _laserTimer.Start();
    }

    private void OnLaserFadeTick(object? sender, EventArgs e)
    {
        for (int i = _laserFading.Count - 1; i >= 0; i--)
        {
            _laserFading[i].Opacity -= 0.09;
            if (_laserFading[i].Opacity <= 0)
            {
                LaserCanvas.Children.Remove(_laserFading[i]);
                _laserFading.RemoveAt(i);
            }
        }
        if (_laserFading.Count == 0) _laserTimer?.Stop();
    }
}
