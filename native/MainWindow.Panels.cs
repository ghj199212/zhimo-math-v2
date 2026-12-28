using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ZhimoMath;

/// <summary>
/// 触控面板：笔/荧光笔/橡皮/套索选项、常用色、选中浮动条、
/// 设置页（参考图）、模板/背景面板。全部代码构建，无 XAML 绑定风险。
/// </summary>
public partial class MainWindow
{
    private AppSettings _settings = new();
    private Color _penColor = Color.FromRgb(0x1C, 0x24, 0x36);
    private double _penThickness = 3;
    private Color _markerColor = Color.FromRgb(0xFF, 0xDB, 0x30);
    private double _markerThickness = 4;
    private double _markerOpacity = 0.55;
    private readonly List<ElementData> _selectedElements = new();

    private static readonly string[] QuickPalette =
        { "#1C2436", "#2464E9", "#ED4049", "#19A469", "#F49A23", "#9659E8", "#FFDB30", "#FFFFFF" };
    private static readonly string[] MarkerPalette =
        { "#FFDB30", "#7ED957", "#5EC8E8", "#FF9EC6", "#F49A23", "#C39BFF" };
    private static readonly string[] BgPalette =
        { "#FFFFFF", "#F7F3D9", "#F2F2F2", "#E4F2E4", "#DCE6F7", "#2B3358", "#06402F", "#1A1A1A" };

    private Color ActiveColor => _tool == Tool.Marker ? _markerColor : _penColor;

    private void InitSettings()
    {
        _settings = AppSettings.Load();
        _penColor = ParseColor(_settings.PenColor);
        _penThickness = _settings.PenThickness;
        _markerColor = ParseColor(_settings.MarkerColor);
        _markerThickness = _settings.MarkerThickness;
        _markerOpacity = _settings.MarkerOpacity;
        ApplySettingsToUi();
    }

    private void PersistToolSettings()
    {
        _settings.PenColor = Hex(_penColor);
        _settings.PenThickness = _penThickness;
        _settings.MarkerColor = Hex(_markerColor);
        _settings.MarkerThickness = _markerThickness;
        _settings.MarkerOpacity = _markerOpacity;
        // 只有笔工具才更新笔种；荧光/橡皮等工具改色不能把钢笔记忆冲成圆珠笔
        if (_tool is Tool.Ball or Tool.Fountain)
            _settings.PenKind = _tool == Tool.Fountain ? "fountain" : "ball";
        _settings.Save();
    }

    internal static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>把设置应用到界面：工具栏位置/常用色/激光笔显隐/笔标签。</summary>
    private void ApplySettingsToUi()
    {
        Grid.SetRow(ToolbarHost, _settings.ToolbarPosition == "顶部" ? 1 : 3);
        ToolLaser.Visibility = _settings.LaserEnabled ? Visibility.Visible : Visibility.Collapsed;
        PenLabel.Text = _settings.PenKind == "fountain" ? "钢笔" : "圆珠笔";
        BuildQuickColors();
        ApplyPen();
    }

    // ---------------- 常用色（黑蓝红常驻） ----------------

    private void BuildQuickColors()
    {
        QuickColors.Children.Clear();
        int count = Math.Clamp(_settings.ToolbarColorCount, 1, QuickPalette.Length);
        for (int i = 0; i < count; i++)
        {
            string hex = QuickPalette[i];
            var color = ParseColor(hex);
            bool active = ActiveColor == color;
            var btn = new Button
            {
                // 8 个常用色时收窄，1280 逻辑宽（4K/300%）工具栏不溢出
                Width = count > 5 ? 40 : 44, Height = 48, Margin = new Thickness(1, 0, 1, 0),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Content = new Ellipse
                {
                    Width = active ? 30 : 24, Height = active ? 30 : 24,
                    Fill = new SolidColorBrush(color),
                    Stroke = new SolidColorBrush(active
                        ? Color.FromRgb(0x24, 0x64, 0xE9)
                        : Color.FromRgb(0xC9, 0xD4, 0xE6)),
                    StrokeThickness = active ? 2.5 : 1,
                },
                ToolTip = i switch { 0 => "黑色", 1 => "蓝色", 2 => "红色", _ => hex },
            };
            btn.Click += (_, _) => SetActiveColor(color);
            QuickColors.Children.Add(btn);
        }
    }

    private void SetActiveColor(Color color)
    {
        if (_tool == Tool.Marker) _markerColor = color;
        else _penColor = color;
        ApplyPen();
        BuildQuickColors();
        PersistToolSettings();
    }

    // ---------------- 通用面板控件 ----------------

    private static TextBlock PanelTitle(string text) => new()
    {
        Text = text, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x86, 0x99)),
        Margin = new Thickness(2, 10, 0, 8),
    };

    private Button OptionButton(string text, bool selected, Action onClick, double width = 0)
    {
        var btn = new Button
        {
            Content = text,
            Height = 44,
            MinWidth = width > 0 ? width : 84,
            Margin = new Thickness(3),
            FontSize = 14,
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(selected ? 2 : 1),
            BorderBrush = new SolidColorBrush(selected
                ? Color.FromRgb(0x24, 0x64, 0xE9) : Color.FromRgb(0xDF, 0xE6, 0xF0)),
            Background = new SolidColorBrush(selected
                ? Color.FromRgb(0xE7, 0xEE, 0xFC) : Colors.White),
            Foreground = new SolidColorBrush(Color.FromRgb(0x1C, 0x24, 0x36)),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private WrapPanel ColorRow(string[] palette, Color current, Action<Color> pick)
    {
        var panel = new WrapPanel();
        foreach (string hex in palette)
        {
            var color = ParseColor(hex);
            bool active = color == current;
            var btn = new Button
            {
                Width = 46, Height = 46, Margin = new Thickness(2),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Content = new Ellipse
                {
                    Width = active ? 36 : 30, Height = active ? 36 : 30,
                    Fill = new SolidColorBrush(color),
                    Stroke = new SolidColorBrush(active
                        ? Color.FromRgb(0x24, 0x64, 0xE9)
                        : Color.FromRgb(0xC9, 0xD4, 0xE6)),
                    StrokeThickness = active ? 3 : 1,
                },
            };
            btn.Click += (_, _) => pick(color);
            panel.Children.Add(btn);
        }
        return panel;
    }

    private StackPanel ThicknessRows(double[] steps, double current, Action<double> pick)
    {
        var panel = new StackPanel();
        foreach (double step in steps)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = step.ToString("0"), Width = 30, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(new Border
            {
                Width = 150, Height = Math.Max(2, step),
                Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x24, 0x36)),
                CornerRadius = new CornerRadius(step / 2),
                VerticalAlignment = VerticalAlignment.Center,
            });
            bool selected = Math.Abs(step - current) < 0.01;
            var btn = new Button
            {
                Content = row, Height = 40, Margin = new Thickness(0, 0, 0, 4),
                Padding = new Thickness(12, 0, 12, 0), Cursor = Cursors.Hand,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                BorderThickness = new Thickness(selected ? 2 : 1),
                BorderBrush = new SolidColorBrush(selected
                    ? Color.FromRgb(0x24, 0x64, 0xE9) : Color.FromRgb(0xDF, 0xE6, 0xF0)),
                Background = new SolidColorBrush(selected
                    ? Color.FromRgb(0xE7, 0xEE, 0xFC) : Colors.White),
            };
            double captured = step;
            btn.Click += (_, _) => pick(captured);
            panel.Children.Add(btn);
        }
        return panel;
    }

    // ---------------- 笔 / 荧光笔面板 ----------------

    private void ShowPenPanel()
    {
        PenPanel.Children.Clear();
        PenPanel.Children.Add(new TextBlock
        {
            Text = "笔", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, 0, 0, 4),
        });
        var kindRow = new WrapPanel();
        kindRow.Children.Add(OptionButton("圆珠笔", _tool == Tool.Ball, () =>
        {
            SetTool(Tool.Ball); PersistToolSettings(); ShowPenPanel();
        }, 130));
        kindRow.Children.Add(OptionButton("钢笔", _tool == Tool.Fountain, () =>
        {
            SetTool(Tool.Fountain); PersistToolSettings(); ShowPenPanel();
        }, 130));
        PenPanel.Children.Add(kindRow);
        PenPanel.Children.Add(PanelTitle("颜色（黑 / 蓝 / 红常用）"));
        PenPanel.Children.Add(ColorRow(QuickPalette, _penColor, c =>
        {
            _penColor = c; ApplyPen(); BuildQuickColors(); PersistToolSettings(); ShowPenPanel();
        }));
        PenPanel.Children.Add(PanelTitle("粗细"));
        PenPanel.Children.Add(ThicknessRows(
            new double[] { 1, 2, 3, 4, 6, 8 }, _penThickness, v =>
            {
                _penThickness = v; ApplyPen(); PersistToolSettings(); ShowPenPanel();
            }));
        PenPopup.PlacementTarget = ToolPen;
        PenPopup.IsOpen = true;
    }

    private void ShowMarkerPanel()
    {
        MarkerPanel.Children.Clear();
        MarkerPanel.Children.Add(new TextBlock
        {
            Text = "荧光笔", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, 0, 0, 4),
        });
        MarkerPanel.Children.Add(PanelTitle("颜色"));
        MarkerPanel.Children.Add(ColorRow(MarkerPalette, _markerColor, c =>
        {
            _markerColor = c; ApplyPen(); BuildQuickColors(); PersistToolSettings(); ShowMarkerPanel();
        }));
        MarkerPanel.Children.Add(PanelTitle("粗细"));
        MarkerPanel.Children.Add(ThicknessRows(
            new double[] { 2, 3, 4, 6, 8 }, _markerThickness, v =>
            {
                _markerThickness = v; ApplyPen(); PersistToolSettings(); ShowMarkerPanel();
            }));
        MarkerPanel.Children.Add(PanelTitle("透明度"));
        var opacityRow = new WrapPanel();
        foreach (var (label, value) in new[] { ("淡", 0.3), ("中", 0.55), ("浓", 0.85) })
        {
            double captured = value;
            opacityRow.Children.Add(OptionButton(label,
                Math.Abs(_markerOpacity - value) < 0.01, () =>
                {
                    _markerOpacity = captured; ApplyPen(); PersistToolSettings(); ShowMarkerPanel();
                }, 80));
        }
        MarkerPanel.Children.Add(opacityRow);
        MarkerPopup.PlacementTarget = ToolMarker;
        MarkerPopup.IsOpen = true;
    }

    // ---------------- 橡皮 / 套索面板 ----------------

    private void ShowEraserPanel()
    {
        EraserPanel.Children.Clear();
        EraserPanel.Children.Add(new TextBlock
        {
            Text = "橡皮", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, 0, 0, 4),
        });
        var modeRow = new WrapPanel();
        modeRow.Children.Add(OptionButton("擦除整个笔画", _settings.EraserByStroke, () =>
        {
            _settings.EraserByStroke = true; _settings.Save(); SetTool(Tool.Eraser); ShowEraserPanel();
        }, 132));
        modeRow.Children.Add(OptionButton("局部擦除", !_settings.EraserByStroke, () =>
        {
            _settings.EraserByStroke = false; _settings.Save(); SetTool(Tool.Eraser); ShowEraserPanel();
        }, 132));
        EraserPanel.Children.Add(modeRow);
        EraserPanel.Children.Add(PanelTitle("橡皮大小"));
        var sizeRow = new WrapPanel();
        foreach (var (label, size) in new[] { ("小", 16.0), ("中", 30.0), ("大", 56.0), ("特大", 90.0) })
        {
            double captured = size;
            sizeRow.Children.Add(OptionButton(label,
                Math.Abs(_settings.EraserSize - size) < 0.01, () =>
                {
                    _settings.EraserSize = captured; _settings.Save();
                    SetTool(Tool.Eraser); ShowEraserPanel();
                }, 62));
        }
        EraserPanel.Children.Add(sizeRow);
        EraserPopup.PlacementTarget = ToolEraser;
        EraserPopup.IsOpen = true;
    }

    private void ShowLassoPanel()
    {
        LassoPanel.Children.Clear();
        LassoPanel.Children.Add(new TextBlock
        {
            Text = "套索", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, 0, 0, 4),
        });
        var row = new WrapPanel();
        row.Children.Add(OptionButton("自由套索", _settings.LassoMode == "free", () =>
        {
            _settings.LassoMode = "free"; _settings.Save(); SetTool(Tool.Lasso); ShowLassoPanel();
        }, 132));
        row.Children.Add(OptionButton("矩形套索", _settings.LassoMode == "rect", () =>
        {
            _settings.LassoMode = "rect"; _settings.Save(); SetTool(Tool.Lasso); ShowLassoPanel();
        }, 132));
        LassoPanel.Children.Add(row);
        LassoPanel.Children.Add(new TextBlock
        {
            Text = "圈选后可用下方浮动条改颜色、粗细、填充、复制、旋转、删除。",
            FontSize = 12.5, Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x86, 0x99)),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 2, 0),
        });
        LassoPopup.PlacementTarget = ToolLasso;
        LassoPopup.IsOpen = true;
    }

    // ---------------- 选中浮动条 ----------------

    private void UpdateSelectionBar()
    {
        int strokeCount = _note == null ? 0 : Ink.GetSelectedStrokes().Count;
        int elementCount = _selectedElements.Count;
        if (strokeCount == 0 && elementCount == 0)
        {
            SelectionBar.Visibility = Visibility.Collapsed;
            return;
        }
        SelectionLabel.Text = strokeCount > 0 && elementCount > 0
            ? $"已选 {strokeCount} 笔 + {elementCount} 个元素"
            : strokeCount > 0 ? $"已选 {strokeCount} 笔" : $"已选 {elementCount} 个元素";
        bool canFill = _selectedElements.Any(e => e.Kind is "shape" or "tape");
        BtnSelectionFill.Visibility = canFill ? Visibility.Visible : Visibility.Collapsed;
        bool canEdit = _selectedElements.Count == 1 &&
                       _selectedElements[0].Kind is "text" or "graph" or "tape";
        BtnSelectionEdit.Visibility = canEdit ? Visibility.Visible : Visibility.Collapsed;
        BtnSelectionEdit.Content = _selectedElements.Count == 1 &&
                                   _selectedElements[0].Kind == "tape"
            ? (_selectedElements[0].TapeHidden ? "揭开" : "盖上") : "编辑";

        SelectionColors.Children.Clear();
        foreach (string hex in QuickPalette.Take(5))
        {
            var color = ParseColor(hex);
            var btn = new Button
            {
                Width = 40, Height = 40, Margin = new Thickness(1),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Content = new Ellipse
                {
                    Width = 26, Height = 26,
                    Fill = new SolidColorBrush(color),
                    Stroke = new SolidColorBrush(Color.FromRgb(0xC9, 0xD4, 0xE6)),
                    StrokeThickness = 1,
                },
            };
            btn.Click += (_, _) => ApplySelectionColor(color, fill: false);
            SelectionColors.Children.Add(btn);
        }
        SelectionBar.Visibility = Visibility.Visible;
    }

    private void ApplySelectionColor(Color color, bool fill)
    {
        if (_note == null) return;
        PushUndo();
        if (!fill)
        {
            foreach (var stroke in Ink.GetSelectedStrokes())
            {
                var attrs = stroke.DrawingAttributes.Clone();
                attrs.Color = color;
                stroke.DrawingAttributes = attrs;
            }
        }
        foreach (var el in _selectedElements)
        {
            if (fill && el.Kind is "shape" or "tape") el.FillColor = Hex(color);
            else if (!fill) el.Color = Hex(color);
        }
        if (_selectedElements.Count > 0) RebuildElements();
        ScheduleSave();
        UpdateSelectionBar();
    }

    private void OnSelectionFill(object sender, RoutedEventArgs e)
    {
        // 填充色在常用色里轮换：无填充 -> 浅蓝 -> 浅黄 -> 浅绿 -> 无填充
        string[] cycle = { "", "#DCE6F7", "#FFF3B0", "#D8F3DC", "#FADCE8" };
        var first = _selectedElements.FirstOrDefault(e => e.Kind is "shape" or "tape");
        if (first == null) return;
        int idx = Array.IndexOf(cycle, first.FillColor);
        string next = cycle[(idx + 1) % cycle.Length];
        PushUndo();
        foreach (var el in _selectedElements.Where(e => e.Kind is "shape" or "tape"))
            el.FillColor = next;
        RebuildElements();
        ScheduleSave();
    }

    private void ChangeSelectionThickness(double delta)
    {
        if (_note == null) return;
        PushUndo();
        foreach (var stroke in Ink.GetSelectedStrokes())
        {
            var attrs = stroke.DrawingAttributes.Clone();
            attrs.Width = Math.Clamp(attrs.Width + delta, 1, 40);
            attrs.Height = Math.Clamp(attrs.Height + delta, 1, 40);
            stroke.DrawingAttributes = attrs;
        }
        foreach (var el in _selectedElements)
        {
            if (el.Kind == "shape")
                el.StrokeWidth = Math.Clamp(el.StrokeWidth + delta, 1, 16);
            else if (el.Kind == "text")
                el.FontSize = Math.Clamp(el.FontSize + delta * 2, 12, 72);
        }
        if (_selectedElements.Count > 0) RebuildElements();
        ScheduleSave();
    }

    private void OnSelectionThinner(object sender, RoutedEventArgs e) =>
        ChangeSelectionThickness(-1);

    private void OnSelectionThicker(object sender, RoutedEventArgs e) =>
        ChangeSelectionThickness(1);

    private void OnSelectionCopy(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        var strokes = Ink.GetSelectedStrokes();
        if (strokes.Count == 0 && _selectedElements.Count == 0) return;
        PushUndo();
        var clones = new System.Windows.Ink.StrokeCollection();
        foreach (var stroke in strokes)
        {
            var clone = stroke.Clone();
            var matrix = new Matrix();
            matrix.Translate(36, 36);
            clone.Transform(matrix, false);
            clones.Add(clone);
        }
        foreach (var clone in clones) Ink.Strokes.Add(clone);
        var newElements = new List<ElementData>();
        foreach (var el in _selectedElements)
        {
            var clone = el.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.X += 36;
            clone.Y += 36;
            CurrentPage.Elements.Add(clone);
            newElements.Add(clone);
        }
        RebuildElements();
        _selectedElements.Clear();
        _selectedElements.AddRange(newElements);
        if (clones.Count > 0) Ink.Select(clones);
        ScheduleSave();
        UpdateSelectionBar();
    }

    private void OnSelectionRotate(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        var strokes = Ink.GetSelectedStrokes();
        if (strokes.Count == 0 && _selectedElements.Count == 0) return;
        PushUndo();
        if (strokes.Count > 0)
        {
            var bounds = strokes.GetBounds();
            var matrix = new Matrix();
            matrix.RotateAt(15, bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
            foreach (var stroke in strokes) stroke.Transform(matrix, false);
        }
        foreach (var el in _selectedElements)
            el.Rotation = (el.Rotation + 15) % 360;
        if (_selectedElements.Count > 0) RebuildElements();
        ScheduleSave();
    }

    private void OnSelectionEdit(object sender, RoutedEventArgs e)
    {
        if (_selectedElements.Count != 1) return;
        var el = _selectedElements[0];
        if (el.Kind == "graph") { EditGraph(el); return; }
        if (el.Kind == "tape")
        {
            el.TapeHidden = !el.TapeHidden;
            RebuildElements();
            ScheduleSave();
            UpdateSelectionBar();
            return;
        }
        if (el.Kind == "text")
        {
            SetTool(Tool.Text);
            foreach (var child in ElementCanvas.Children)
            {
                if (child is TextBox box && box.Tag == el)
                {
                    box.IsReadOnly = false;
                    box.Focus();
                    box.SelectAll();
                    break;
                }
            }
        }
    }

    private void OnSelectionDelete(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        var strokes = Ink.GetSelectedStrokes();
        if (strokes.Count == 0 && _selectedElements.Count == 0) return;
        PushUndo();
        if (strokes.Count > 0) Ink.Strokes.Remove(strokes);
        foreach (var el in _selectedElements) CurrentPage.Elements.Remove(el);
        _selectedElements.Clear();
        RebuildElements();
        ScheduleSave();
        UpdateSelectionBar();
    }

    private void OnSelectionClose(object sender, RoutedEventArgs e) => ClearSelection();

    private void ClearSelection()
    {
        _selectedElements.Clear();
        if (_note != null && _tool == Tool.Lasso)
            Ink.Select(new System.Windows.Ink.StrokeCollection());
        SelectionBar.Visibility = Visibility.Collapsed;
        RefreshSelectionOutlines();
    }

    private void SelectElement(ElementData el, bool additive = false)
    {
        if (!additive) _selectedElements.Clear();
        if (!_selectedElements.Contains(el)) _selectedElements.Add(el);
        RefreshSelectionOutlines();
        UpdateSelectionBar();
    }

    /// <summary>只刷新选中描边，不重建元素（避免打断正在进行的拖动）。</summary>
    private void RefreshSelectionOutlines()
    {
        for (int i = ElementCanvas.Children.Count - 1; i >= 0; i--)
        {
            if (ElementCanvas.Children[i] is FrameworkElement fe &&
                fe.Tag as string == "selection-outline")
                ElementCanvas.Children.RemoveAt(i);
        }
        foreach (var el in _selectedElements)
        {
            var outline = new Border
            {
                Width = el.W + 12, Height = el.H + 12,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x24, 0x64, 0xE9)),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(6),
                IsHitTestVisible = false,
                Tag = "selection-outline",
            };
            Canvas.SetLeft(outline, el.X - 6);
            Canvas.SetTop(outline, el.Y - 6);
            if (el.Rotation != 0)
                outline.RenderTransform = new RotateTransform(
                    el.Rotation, (el.W + 12) / 2, (el.H + 12) / 2);
            ElementCanvas.Children.Add(outline);
        }
    }

    // ---------------- 模板 / 背景面板（参考图） ----------------

    private void ShowTemplatePanel()
    {
        TemplatePanel.Children.Clear();
        var header = new DockPanel();
        var close = new Button
        {
            Content = "✕", Width = 40, Height = 40, FontSize = 15,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
        };
        close.Click += (_, _) => TemplatePopup.IsOpen = false;
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock
        {
            Text = "背景色", FontSize = 16, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        TemplatePanel.Children.Add(header);

        var bgRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        string currentBg = _note == null ? "#FFFFFF" : CurrentPage.BgColor;
        foreach (string hex in BgPalette)
        {
            string captured = hex;
            bool active = string.Equals(hex, currentBg, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Width = 72, Height = 58, Margin = new Thickness(3),
                Background = new SolidColorBrush(ParseColor(hex)),
                BorderBrush = new SolidColorBrush(active
                    ? Color.FromRgb(0x1C, 0x24, 0x36) : Color.FromRgb(0xC9, 0xD4, 0xE6)),
                BorderThickness = new Thickness(active ? 2.5 : 1),
                Cursor = Cursors.Hand,
            };
            btn.Click += (_, _) =>
            {
                if (_note == null) return;
                CurrentPage.BgColor = captured;
                RefreshTemplateViews();
                ScheduleSave();
                ShowTemplatePanel();
            };
            bgRow.Children.Add(btn);
        }
        TemplatePanel.Children.Add(bgRow);

        TemplatePanel.Children.Add(PanelTitle("模板"));
        var tplRow = new WrapPanel();
        foreach (var (kind, label) in new[]
                 { ("plain", "空白"), ("ruled", "横线"), ("grid", "网格"), ("dots", "点阵") })
        {
            string captured = kind;
            bool active = _note != null && CurrentPage.Paper == kind;
            var preview = new PaperBackground
            {
                Paper = kind,
                BgColor = _note == null ? Colors.White : ParseColor(CurrentPage.BgColor),
                Spacing = 18,
                Width = 68, Height = 52,
            };
            var stack = new StackPanel();
            stack.Children.Add(preview);
            stack.Children.Add(new TextBlock
            {
                Text = label, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0),
            });
            var btn = new Button
            {
                Content = stack, Width = 78, Height = 84, Margin = new Thickness(3),
                Background = Brushes.White, Cursor = Cursors.Hand,
                BorderBrush = new SolidColorBrush(active
                    ? Color.FromRgb(0x1C, 0x24, 0x36) : Color.FromRgb(0xC9, 0xD4, 0xE6)),
                BorderThickness = new Thickness(active ? 2.5 : 1),
            };
            btn.Click += (_, _) =>
            {
                if (_note == null) return;
                CurrentPage.Paper = captured;
                RefreshTemplateViews();
                ScheduleSave();
                ShowTemplatePanel();
            };
            tplRow.Children.Add(btn);
        }
        TemplatePanel.Children.Add(tplRow);

        TemplatePanel.Children.Add(PanelTitle("间距"));
        var spacingRow = new WrapPanel();
        double currentSpacing = _note == null ? 40 : CurrentPage.Spacing;
        foreach (double spacing in new double[] { 24, 32, 40, 56, 72 })
        {
            double captured = spacing;
            spacingRow.Children.Add(OptionButton(spacing.ToString("0"),
                Math.Abs(currentSpacing - spacing) < 0.01, () =>
                {
                    if (_note == null) return;
                    CurrentPage.Spacing = captured;
                    RefreshTemplateViews();
                    ScheduleSave();
                    ShowTemplatePanel();
                }, 58));
        }
        TemplatePanel.Children.Add(spacingRow);
        TemplatePopup.PlacementTarget = BtnTemplate;
        TemplatePopup.IsOpen = true;
    }

    private void RefreshTemplateViews()
    {
        ApplyPageBackground();
        if (_continuous) BuildContinuous();   // 连续模式下模板改动也要立刻可见
    }

    /// <summary>把当前页背景色/纸纹/间距应用到画布。</summary>
    private void ApplyPageBackground()
    {
        if (_note == null) return;
        var page = CurrentPage;
        Paper.Paper = page.Paper;
        Paper.BgColor = ParseColor(page.BgColor);
        Paper.Spacing = page.Spacing;
        PageBorder.Background = new SolidColorBrush(ParseColor(page.BgColor));
    }

    // ---------------- 设置页（参考图） ----------------

    private StackPanel SettingSection(string title)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        panel.Children.Add(new TextBlock
        {
            Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1C, 0x24, 0x36)),
            Margin = new Thickness(0, 0, 0, 6),
        });
        SettingsPanel.Children.Add(panel);
        return panel;
    }

    private void AddSwitch(StackPanel parent, string label, bool value, Action<bool> onChange)
    {
        var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
        var toggle = new ToggleButton
        {
            Style = (Style)FindResource("SwitchBtn"),
            IsChecked = value,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var state = new TextBlock
        {
            Text = value ? "开" : "关", FontSize = 14, Width = 34,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        toggle.Click += (_, _) =>
        {
            bool v = toggle.IsChecked == true;
            state.Text = v ? "开" : "关";
            onChange(v);
        };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(toggle);
        right.Children.Add(state);
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(right);
        row.Children.Add(new TextBlock
        {
            Text = label, FontSize = 14.5, VerticalAlignment = VerticalAlignment.Center,
        });
        parent.Children.Add(row);
    }

    private void AddCombo(StackPanel parent, string label, string[] options,
                          string current, Action<string> onChange)
    {
        parent.Children.Add(new TextBlock
        {
            Text = label, FontSize = 14.5, Margin = new Thickness(0, 8, 0, 5),
        });
        var combo = new ComboBox
        {
            Height = 42, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = 190,
        };
        foreach (string option in options) combo.Items.Add(option);
        combo.SelectedItem = options.Contains(current) ? current : options[0];
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string v) onChange(v);
        };
        parent.Children.Add(combo);
    }

    private void BuildSettingsPanel()
    {
        SettingsPanel.Children.Clear();
        SettingsPanel.Children.Add(new TextBlock
        {
            Text = "设置", FontSize = 19, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1C, 0x24, 0x36)),
        });

        var draw = SettingSection("绘图");
        AddSwitch(draw, "用手指绘图", _settings.FingerDraw, v =>
        {
            _settings.FingerDraw = v; _settings.Save();
            if (_continuous) ApplyToolToContinuous();   // 同步连续模式手指滑动翻页
        });
        AddSwitch(draw, "压感", _settings.Pressure, v =>
        {
            _settings.Pressure = v; _settings.Save(); ApplyPen();
        });
        AddSwitch(draw, "手写停顿修正", _settings.Correction, v =>
        {
            _settings.Correction = v; _settings.Save();
        });

        var pdf = SettingSection("PDF");
        AddCombo(pdf, "PDF 布局", new[] { "分页显示", "连续显示" }, _settings.PdfLayout, v =>
        {
            _settings.PdfLayout = v; _settings.Save();
            if (_note != null) SetContinuous(v == "连续显示");
        });
        AddSwitch(pdf, "反转 PDF 颜色", _settings.InvertPdf, v =>
        {
            _settings.InvertPdf = v; _settings.Save();
            if (_note != null) LoadPage(_pageIndex);
            if (_continuous) BuildContinuous();
        });

        var toolbar = SettingSection("工具栏");
        AddCombo(toolbar, "颜色个数", new[] { "3", "5", "8" },
            _settings.ToolbarColorCount.ToString(), v =>
            {
                _settings.ToolbarColorCount = int.Parse(v);
                _settings.Save(); BuildQuickColors();
            });
        AddCombo(toolbar, "位置", new[] { "顶部", "底部" }, _settings.ToolbarPosition, v =>
        {
            _settings.ToolbarPosition = v; _settings.Save(); ApplySettingsToUi();
        });
        AddCombo(toolbar, "图形面板", new[] { "左边", "右边" }, _settings.ShapePanelSide, v =>
        {
            _settings.ShapePanelSide = v; _settings.Save();
        });
        AddSwitch(toolbar, "激光笔", _settings.LaserEnabled, v =>
        {
            _settings.LaserEnabled = v; _settings.Save(); ApplySettingsToUi();
            if (!v && _tool == Tool.Laser) SetTool(Tool.Move);
        });

        var gesture = SettingSection("手势");
        AddSwitch(gesture, "长按粘贴", _settings.LongPressPaste, v =>
        {
            _settings.LongPressPaste = v; _settings.Save();
        });
        gesture.Children.Add(new TextBlock
        {
            Text = "长按页面空白处粘贴剪贴板图片/文字；长按元素选中编辑。",
            FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x7A, 0x86, 0x99)),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });

        var about = SettingSection("关于");
        about.Children.Add(new TextBlock
        {
            Text = "知墨笔记 原生版 v2.2.0\n作者：高洪吉",
            FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x5A, 0x65, 0x77)),
            LineHeight = 20,
        });
        about.Children.Add(new TextBlock
        {
            Text = "数据位置：" + Store.DataDir,
            FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x94, 0xA6)),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
        var openFolder = new Button
        {
            Content = "打开数据文件夹", Style = (Style)FindResource("CardBtn"),
            Height = 38, Margin = new Thickness(0, 10, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        openFolder.Click += OnOpenDataFolder;
        about.Children.Add(openFolder);
    }

    // ---------------- 长按粘贴 / 长按选中 ----------------

    private readonly System.Windows.Threading.DispatcherTimer _longPressTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(650),
    };
    private Point _longPressPoint;
    private bool _longPressArmed;

    private void HookLongPress()
    {
        _longPressTimer.Tick += (_, _) =>
        {
            _longPressTimer.Stop();
            if (!_longPressArmed || _note == null) return;
            _longPressArmed = false;
            if (_tool != Tool.Move) return;
            // 平移中长按不触发（鼠标已移动则放弃）
            if (Distance(Mouse.GetPosition(ElementCanvas), _longPressPoint) > 14) return;
            // 长按元素：选中编辑；长按空白：粘贴（若开启）
            var hit = ElementCanvas.InputHitTest(_longPressPoint) as DependencyObject;
            while (hit != null)
            {
                if (hit is FrameworkElement fe && fe.Tag is ElementData el)
                {
                    SelectElement(el);
                    return;
                }
                hit = VisualTreeHelper.GetParent(hit);
            }
            if (_settings.LongPressPaste) PasteFromClipboard(_longPressPoint);
        };
        // 必须用 handledEventsToo：移动工具的平移处理在 ScrollViewer 层
        // 先把 PreviewMouseDown 标为已处理，普通订阅永远收不到，长按粘贴失效
        PageGrid.AddHandler(UIElement.PreviewMouseDownEvent,
            new MouseButtonEventHandler((_, e) =>
            {
                if (_tool != Tool.Move || e.ChangedButton != MouseButton.Left) return;
                _longPressPoint = e.GetPosition(ElementCanvas);
                _longPressArmed = true;
                _longPressTimer.Stop();
                _longPressTimer.Start();
            }), handledEventsToo: true);
        PageGrid.AddHandler(UIElement.PreviewMouseMoveEvent,
            new MouseEventHandler((_, e) =>
            {
                if (!_longPressArmed) return;
                if (Distance(e.GetPosition(ElementCanvas), _longPressPoint) > 14)
                {
                    _longPressArmed = false;
                    _longPressTimer.Stop();
                }
            }), handledEventsToo: true);
        PageGrid.AddHandler(UIElement.PreviewMouseUpEvent,
            new MouseButtonEventHandler((_, _) =>
            {
                _longPressArmed = false;
                _longPressTimer.Stop();
            }), handledEventsToo: true);
    }

    private void PasteFromClipboard(Point pos)
    {
        if (_note == null || _continuous) return;   // 元素只在单页模式可见/可编辑
        try
        {
            if (Clipboard.ContainsImage() && Clipboard.GetImage() is BitmapSource image)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                string base64;
                using (var ms = new System.IO.MemoryStream())
                {
                    encoder.Save(ms);
                    base64 = Convert.ToBase64String(ms.ToArray());
                }
                var page = CurrentPage;
                double w = Math.Min(page.Width * 0.6, image.PixelWidth);
                double h = w * image.PixelHeight / Math.Max(1, image.PixelWidth);
                if (h > page.Height * 0.7)
                {
                    h = page.Height * 0.7;
                    w = h * image.PixelWidth / Math.Max(1, image.PixelHeight);
                }
                PushUndo();
                var el = new ElementData
                {
                    Kind = "image",
                    X = Math.Clamp(pos.X, 0, Math.Max(0, page.Width - w)),
                    Y = Math.Clamp(pos.Y, 0, Math.Max(0, page.Height - h)),
                    W = w, H = h, ImageBase64 = base64,
                };
                CurrentPage.Elements.Add(el);
                RebuildElements();
                SelectElement(el);
                ScheduleSave();
            }
            else if (Clipboard.ContainsText() && Clipboard.GetText().Trim() is { Length: > 0 } text)
            {
                PushUndo();
                var el = new ElementData
                {
                    Kind = "text",
                    X = pos.X, Y = pos.Y, W = 380, H = 110,
                    Text = text.Trim(), FontSize = 26,
                    Color = Hex(_penColor),
                };
                CurrentPage.Elements.Add(el);
                RebuildElements();
                SelectElement(el);
                ScheduleSave();
            }
        }
        catch { /* 剪贴板被占用时忽略 */ }
    }
}
