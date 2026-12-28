using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ZhimoMath;

/// <summary>编辑器：页面加载/保存、页操作、缩放平移、缩略图、导出。</summary>
public partial class MainWindow
{
    // ---------------- 页面加载与保存 ----------------

    private void LoadPage(int index, bool syncPrevious = true)
    {
        if (_note == null) return;
        if (syncPrevious) SyncCurrentPageToData();
        _pageIndex = Math.Clamp(index, 0, _note.Pages.Count - 1);
        var page = CurrentPage;
        PageGrid.Width = page.Width;
        PageGrid.Height = page.Height;
        ApplyPageBackground();
        var bg = LoadBackgroundImage(page);
        if (bg != null && _settings.InvertPdf) bg = InvertBitmap(bg);
        PageBackgroundImage.Source = bg;
        PageBackgroundImage.Visibility = bg == null ? Visibility.Collapsed : Visibility.Visible;
        Paper.Visibility = bg == null ? Visibility.Visible : Visibility.Collapsed;
        Ink.Strokes = InkCodec.FromBase64(page.StrokesIsf);
        RebuildElements();
        ClearUndoRedo();
        _suppressPageSelection = true;
        PageList.SelectedIndex = _pageIndex;
        if (PageList.SelectedItem != null) PageList.ScrollIntoView(PageList.SelectedItem);
        _suppressPageSelection = false;
        ApplyZoom();
    }

    /// <summary>把当前画布状态写回数据模型（不落盘）。</summary>
    private void SyncCurrentPageToData()
    {
        if (_note == null) return;
        if (_continuous)
        {
            // 连续模式下单页 Ink 是隐藏的旧画布，绝不能用它覆盖当前页笔迹
            SyncContinuousToData();
            _note.CurrentPage = _pageIndex;
            return;
        }
        SyncElementsFromCanvas();
        CurrentPage.StrokesIsf = InkCodec.ToBase64(Ink.Strokes);
        _note.CurrentPage = _pageIndex;
    }

    private void ScheduleSave()
    {
        SaveStateText.Text = "未保存…";
        _saveTimer.Stop();
        _saveTimer.Start();
        _thumbTimer.Stop();
        _thumbTimer.Start();
    }

    private void SaveNow()
    {
        if (_note == null) return;
        try
        {
            SyncCurrentPageToData();
            UpdateCover();
            Store.Save(_note);
            SaveStateText.Text = $"已保存 {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            SaveStateText.Text = "保存失败";
            MessageBox.Show($"保存失败：{ex.Message}", "知墨笔记",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnPageSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPageSelection || _note == null) return;
        int idx = PageList.SelectedIndex;
        if (idx < 0 || idx == _pageIndex) return;
        if (_continuous)
        {
            _pageIndex = idx;
            if (idx < ContPanel.Children.Count &&
                ContPanel.Children[idx] is FrameworkElement fe)
            {
                double y = fe.TranslatePoint(new Point(0, 0), ContPanel).Y * _zoom;
                ContScroll.ScrollToVerticalOffset(Math.Max(0, y - 20));
            }
            return;
        }
        LoadPage(idx);
    }

    /// <summary>加载 PDF 页背景图（assets 目录文件）。</summary>
    private BitmapImage? LoadBackgroundImage(PageData page, int decodeWidth = 0)
    {
        if (_note == null || string.IsNullOrEmpty(page.BackgroundFile)) return null;
        try
        {
            string path = Store.AssetPath(_note.Id, page.BackgroundFile);
            if (!File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>生成笔记库封面（第一页小图 JPEG base64）。</summary>
    private void UpdateCover()
    {
        if (_note == null || _note.Pages.Count == 0) return;
        // 封面只取第一页：编辑其他页时不必每次保存都重渲染
        if (_pageIndex != 0 && _note.CoverBase64.Length > 0) return;
        try
        {
            var page = _note.Pages[0];
            var bmp = RenderVisual(BuildPageVisual(page, bgDecodeWidth: 720), page.Width, page.Height,
                                   360 / page.Width);
            var encoder = new JpegBitmapEncoder { QualityLevel = 72 };
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            _note.CoverBase64 = Convert.ToBase64String(ms.ToArray());
        }
        catch { /* 封面失败不影响保存 */ }
    }

    // ---------------- PDF 导入 ----------------

    private async void OnImportPdf(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "PDF 文档|*.pdf",
            Title = "导入 PDF 批注",
        };
        if (dlg.ShowDialog(this) != true) return;
        SaveNow();
        var progress = new Progress<(int Done, int Total)>(t =>
        {
            // 笔记库里导入时编辑器状态栏不可见，进度同时写到窗口标题
            string text = t.Total > 0 ? $"导入 PDF {t.Done}/{t.Total} 页…" : $"导入 PDF 第 {t.Done} 页…";
            SaveStateText.Text = text;
            Title = "知墨笔记 - " + text;
        });
        try
        {
            var result = await PdfImport.ImportAsync(dlg.FileName, progress);
            OpenNote(result.Note);
            MessageBox.Show($"已导入 PDF，共 {result.PageCount} 页，可直接在页面上批注。",
                "知墨笔记", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导入 PDF 失败：{ex.Message}", "知墨笔记",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshLibrary();
        }
        finally { Title = "知墨笔记"; }
    }

    // ---------------- 连续滚动模式（简化版） ----------------
    // 多页纵向连排，每页独立 InkCanvas 可直接书写；元素静态显示，
    // 插入/文本/套索/胶带/激光请切回单页模式（切过去会自动切回单页）。
    // 笔/荧光/橡皮/移动同步到各页。

    private readonly List<InkCanvas> _contInks = new();

    private void SetContinuous(bool on)
    {
        if (_note == null) { _continuous = on; return; }
        if (on == _continuous) return;
        // 先按旧模式同步，再翻标志：进连续模式要同步单页画布，
        // 出连续模式要同步各页画布，顺序反了会丢/覆盖笔迹
        if (on) SyncCurrentPageToData(); else SyncContinuousToData();
        _continuous = on;
        ClearUndoRedo();   // 撤销栈是单页快照，连续模式下用会写错页，直接清掉
        if (on)
        {
            _selectedElements.Clear();
            Ink.Select(new StrokeCollection());
            SelectionBar.Visibility = Visibility.Collapsed;
            if (_tool is Tool.Lasso or Tool.Text or Tool.Tape or Tool.Laser)
                SetTool(Tool.Move);   // 这些工具只在单页模式可用
            BuildContinuous();
            PageScroll.Visibility = Visibility.Collapsed;
            ContScroll.Visibility = Visibility.Visible;
        }
        else
        {
            ContScroll.Visibility = Visibility.Collapsed;
            PageScroll.Visibility = Visibility.Visible;
            LoadPage(_pageIndex, syncPrevious: false);
        }
    }

    private void BuildContinuous()
    {
        ContPanel.Children.Clear();
        _contInks.Clear();
        if (_note == null) return;
        for (int i = 0; i < _note.Pages.Count; i++)
        {
            var page = _note.Pages[i];
            int index = i;
            var grid = new Grid { Width = page.Width, Height = page.Height, ClipToBounds = true };
            grid.Children.Add(new PaperBackground
            {
                Paper = page.Paper,
                BgColor = ParseColor(page.BgColor),
                Spacing = page.Spacing,
            });
            var bg = LoadBackgroundImage(page);
            if (bg != null && _settings.InvertPdf) bg = InvertBitmap(bg);
            if (bg != null)
                grid.Children.Add(new Image { Source = bg, Stretch = Stretch.Fill });

        var canvas = new Canvas();
        foreach (var el in page.Elements)
        {
            var visual = BuildStaticElement(el);
            if (visual == null) continue;
            Canvas.SetLeft(visual, el.X);
            Canvas.SetTop(visual, el.Y);
            canvas.Children.Add(visual);
        }
        grid.Children.Add(canvas);
            var ink = new InkCanvas
            {
                Background = Brushes.Transparent,
                Strokes = InkCodec.FromBase64(page.StrokesIsf),
                Tag = index,
            };
            ink.StrokeCollected += (_, _) => OnContStroke(index, ink);
            ink.StrokeErased += (_, _) => OnContStroke(index, ink);
            ink.PreviewTouchDown += (_, e) =>
            {
                if (!_settings.FingerDraw && _tool is Tool.Ball or Tool.Fountain or Tool.Marker)
                    e.Handled = true;
            };
            ink.PreviewStylusDown += (_, _) => _pageIndex = index;
            ink.PreviewMouseDown += (_, _) => _pageIndex = index;
            grid.Children.Add(ink);
            _contInks.Add(ink);

            var border = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xB9, 0xC6, 0xD8)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 22),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = grid,
            };
            border.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 14, ShadowDepth = 2, Opacity = 0.22,
            };
            ContPanel.Children.Add(border);
        }
        ApplyToolToContinuous();
        ContPanel.LayoutTransform = new ScaleTransform(_zoom, _zoom);
    }

    private void OnContStroke(int index, InkCanvas ink)
    {
        if (_note == null || index >= _note.Pages.Count) return;
        _pageIndex = index;
        _note.Pages[index].StrokesIsf = InkCodec.ToBase64(ink.Strokes);
        ScheduleSave();
    }

    private void SyncContinuousToData()
    {
        if (_note == null) return;
        // 页数与画布数不一致说明刚增删页还没重建，此时同步会把笔迹写到错页
        if (_contInks.Count != _note.Pages.Count) return;
        for (int i = 0; i < _contInks.Count && i < _note.Pages.Count; i++)
            _note.Pages[i].StrokesIsf = InkCodec.ToBase64(_contInks[i].Strokes);
    }

    internal void ApplyToolToContinuous()
    {
        foreach (var ink in _contInks)
        {
            ink.EditingMode = Ink.EditingMode;
            ink.DefaultDrawingAttributes = CurrentPenAttrs();
            ink.EraserShape = new EllipseStylusShape(_settings.EraserSize, _settings.EraserSize);
            ink.IsHitTestVisible = Ink.IsHitTestVisible;
        }
        // 手指不绘图时允许手指上下滑动翻页；手指绘图开着则不抢手势
        ContScroll.PanningMode = _settings.FingerDraw &&
            _tool is Tool.Ball or Tool.Fountain or Tool.Marker
            ? PanningMode.None : PanningMode.VerticalOnly;
    }

    // ---------------- 页操作 ----------------

    private void OnAddPage(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        SyncCurrentPageToData();
        var cur = CurrentPage;
        _note.Pages.Insert(_pageIndex + 1, new PageData
        {
            Width = cur.Width,
            Height = cur.Height,
            Paper = cur.Paper,
            BgColor = cur.BgColor,
            Spacing = cur.Spacing,
        });
        if (_continuous) BuildContinuous();
        RebuildThumbs();
        LoadPage(_pageIndex + 1, syncPrevious: false);
        ScheduleSave();
    }

    private void OnDuplicatePage(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        SyncCurrentPageToData();
        _note.Pages.Insert(_pageIndex + 1, CurrentPage.Clone());
        if (_continuous) BuildContinuous();
        RebuildThumbs();
        LoadPage(_pageIndex + 1, syncPrevious: false);
        ScheduleSave();
    }

    private void OnDeletePage(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        if (_note.Pages.Count <= 1)
        {
            MessageBox.Show("至少保留一页。", "知墨笔记",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SyncCurrentPageToData();
        var page = CurrentPage;
        bool hasContent = page.StrokesIsf.Length > 0 || page.Elements.Count > 0;
        if (hasContent &&
            MessageBox.Show("确定删除当前页吗？", "知墨笔记",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _note.Pages.RemoveAt(_pageIndex);
        if (_continuous) BuildContinuous();   // 否则已删页还显示、笔迹同步错位
        RebuildThumbs();
        LoadPage(Math.Min(_pageIndex, _note.Pages.Count - 1), syncPrevious: false);
        ScheduleSave();
    }

    private void OnTemplateMenu(object sender, RoutedEventArgs e) => ShowTemplatePanel();

    private void OnToggleOrientation(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        SyncCurrentPageToData();
        var page = CurrentPage;
        (page.Width, page.Height) = (page.Height, page.Width);
        PageGrid.Width = page.Width;
        PageGrid.Height = page.Height;
        if (_continuous) BuildContinuous(); else FitPage();
        ScheduleSave();
    }

    // ---------------- 缩略图 ----------------

    private void RebuildThumbs()
    {
        _thumbs.Clear();
        if (_note == null) return;
        for (int i = 0; i < _note.Pages.Count; i++)
            _thumbs.Add(new PageThumb { Label = $"第 {i + 1} 页" });
        for (int i = 0; i < _note.Pages.Count; i++) UpdateThumb(i);
    }

    private void UpdateThumb(int index)
    {
        if (_note == null || index < 0 || index >= _note.Pages.Count ||
            index >= _thumbs.Count) return;
        if (index == _pageIndex) SyncCurrentPageToData();
        var page = _note.Pages[index];
        var visual = BuildPageVisual(page, bgDecodeWidth: 440);
        double scale = 220 / page.Width;
        _thumbs[index].Thumb = RenderVisual(visual, page.Width, page.Height, scale);
        _thumbs[index].Label = $"第 {index + 1} 页";
    }

    // ---------------- 缩放与平移 ----------------

    private void ApplyZoom()
    {
        PageGrid.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        ContPanel.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        BtnZoomText.Content = $"{Math.Round(_zoom * 100)}%";
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.2, 4);
        ApplyZoom();
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.2);
    private void OnZoomOut(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.2);

    private void OnFitWidth(object sender, RoutedEventArgs e) => FitWidth();
    private void OnFitPage(object sender, RoutedEventArgs e) => FitPage();

    private void FitWidth()
    {
        if (_note == null || PageScroll.ActualWidth <= 0) return;
        SetZoom((PageScroll.ActualWidth - 56) / CurrentPage.Width);
    }

    private void FitPage()
    {
        if (_note == null || PageScroll.ActualWidth <= 0 || PageScroll.ActualHeight <= 0) return;
        double zw = (PageScroll.ActualWidth - 56) / CurrentPage.Width;
        double zh = (PageScroll.ActualHeight - 56) / CurrentPage.Height;
        SetZoom(Math.Min(zw, zh));
    }

    private void OnPageMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 0.9));
        e.Handled = true;
    }

    private void OnPageScrollSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 让页面在视口中居中（内容小于视口时）
        PageWrap.MinWidth = PageScroll.ActualWidth;
        PageWrap.MinHeight = PageScroll.ActualHeight;
    }

    private bool _panning;
    private Point _panStart;
    private double _panH, _panV;

    private void OnPagePreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        bool wantPan = _tool == Tool.Move || _spaceDown ||
                       e.ChangedButton == MouseButton.Middle;
        if (!wantPan || e.ChangedButton == MouseButton.Right) return;
        if (IsInsideElement(e.OriginalSource as DependencyObject)) return;
        _panning = true;
        _panStart = e.GetPosition(PageScroll);
        _panH = PageScroll.HorizontalOffset;
        _panV = PageScroll.VerticalOffset;
        PageScroll.CaptureMouse();
        e.Handled = true;
    }

    private void OnPagePreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        var pos = e.GetPosition(PageScroll);
        PageScroll.ScrollToHorizontalOffset(_panH - (pos.X - _panStart.X));
        PageScroll.ScrollToVerticalOffset(_panV - (pos.Y - _panStart.Y));
        e.Handled = true;
    }

    private void OnPagePreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        PageScroll.ReleaseMouseCapture();
        e.Handled = true;
    }

    private bool IsInsideElement(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is FrameworkElement fe && fe.Tag is ElementData) return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    // ---------------- 导出 ----------------

    /// <summary>构建一页的离屏视觉（纸纹+元素+笔迹），供缩略图与导出。</summary>
    private Grid BuildPageVisual(PageData page, int bgDecodeWidth = 0)
    {
        var grid = new Grid
        {
            Width = page.Width, Height = page.Height,
            Background = new SolidColorBrush(ParseColor(page.BgColor)),
        };
        grid.Children.Add(new PaperBackground
        {
            Paper = page.Paper,
            BgColor = ParseColor(page.BgColor),
            Spacing = page.Spacing,
        });
        // PDF 页背景图必须进缩略图/封面/导出（此前漏了，缩略图空白）；
        // 缩略图/封面传小 decodeWidth，避免每页全尺寸解码 1600px PNG 卡 UI
        var bg = LoadBackgroundImage(page, bgDecodeWidth);
        if (bg != null && _settings.InvertPdf) bg = InvertBitmap(bg);
        if (bg != null)
            grid.Children.Add(new Image { Source = bg, Stretch = Stretch.Fill });

        var canvas = new Canvas();
        foreach (var el in page.Elements)
        {
            var visual = BuildStaticElement(el);
            if (visual == null) continue;
            Canvas.SetLeft(visual, el.X);
            Canvas.SetTop(visual, el.Y);
            canvas.Children.Add(visual);
        }
        grid.Children.Add(canvas);

        var ink = new InkCanvas
        {
            Background = Brushes.Transparent,
            EditingMode = InkCanvasEditingMode.None,
            Strokes = new System.Windows.Ink.StrokeCollection(
                InkCodec.FromBase64(page.StrokesIsf).Select(st => st.Clone())),
        };
        grid.Children.Add(ink);

        grid.Measure(new Size(page.Width, page.Height));
        grid.Arrange(new Rect(0, 0, page.Width, page.Height));
        grid.UpdateLayout();
        return grid;
    }

    /// <summary>反转位图颜色（反转 PDF 颜色设置）。</summary>
    private static BitmapImage InvertBitmap(BitmapImage source)
    {
        try
        {
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = converted.PixelWidth, h = converted.PixelHeight;
            int stride = w * 4;
            var pixels = new byte[stride * h];
            converted.CopyPixels(pixels, stride, 0);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = (byte)(255 - pixels[i]);
                pixels[i + 1] = (byte)(255 - pixels[i + 1]);
                pixels[i + 2] = (byte)(255 - pixels[i + 2]);
            }
            var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, w, h), pixels, stride, 0);
            wb.Freeze();
            // 转回 BitmapImage 保持返回类型一致
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(wb));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return source; }
    }

    /// <summary>元素静态视觉（缩略图/导出/连续滚动共用）。</summary>
    internal FrameworkElement? BuildStaticElement(ElementData el)
    {
        FrameworkElement? visual = el.Kind switch
        {
            "image" => ImageFromBase64(el.ImageBase64) is { } bmp
                ? new Image { Source = bmp, Width = el.W, Height = el.H, Stretch = Stretch.Fill }
                : null,
            "graph" => new GraphView(el) { Width = el.W, Height = el.H },
            "shape" => new ShapeView(el),
            "tape" => BuildTapeVisual(el),
            _ => new TextBlock
            {
                Text = el.Text,
                FontSize = el.FontSize,
                Foreground = new SolidColorBrush(ParseColor(el.Color)),
                TextWrapping = TextWrapping.Wrap,
                Width = el.W,
                Height = el.H,
                FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, sans-serif"),
            },
        };
        if (visual != null && el.Rotation != 0)
            visual.RenderTransform = new RotateTransform(el.Rotation, el.W / 2, el.H / 2);
        return visual;
    }

    internal static Border BuildTapeVisual(ElementData el)
    {
        // 浮动条「填充」改的是 FillColor，胶带底色优先用它，否则填充对胶带无效
        var color = ParseColor(string.IsNullOrEmpty(el.FillColor) ? el.Color : el.FillColor);
        return new Border
        {
            Width = el.W,
            Height = el.H,
            CornerRadius = new CornerRadius(6),
            Background = el.TapeHidden
                ? new SolidColorBrush(Color.FromArgb(235, color.R, color.G, color.B))
                : new SolidColorBrush(Color.FromArgb(45, color.R, color.G, color.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(160, color.R, color.G, color.B)),
            BorderThickness = new Thickness(1.5),
            Child = new TextBlock
            {
                Text = el.TapeHidden ? "点击揭开" : "",
                FontSize = 13,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private static BitmapSource RenderVisual(Visual visual, double width, double height, double scale)
    {
        int pw = Math.Max(1, (int)Math.Round(width * scale));
        int ph = Math.Max(1, (int)Math.Round(height * scale));
        var rtb = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    private void OnExportPng(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        if (_continuous) SyncContinuousToData(); else SyncCurrentPageToData();
        var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png",
            FileName = $"{SafeFileName(_note.Title)}-第{_pageIndex + 1}页.png",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var page = CurrentPage;
            var bmp = RenderVisual(BuildPageVisual(page), page.Width, page.Height, 2);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = new FileStream(dlg.FileName, FileMode.Create);
            encoder.Save(fs);
            MessageBox.Show("已导出 PNG。", "知墨笔记", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出 PNG 失败：{ex.Message}", "知墨笔记",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnExportPdf(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        if (_continuous) SyncContinuousToData(); else SyncCurrentPageToData();
        var dlg = new SaveFileDialog
        {
            Filter = "PDF 文档|*.pdf",
            FileName = $"{SafeFileName(_note.Title)}.pdf",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var pages = _note.Pages
                .Select(p => RenderVisual(BuildPageVisual(p), p.Width, p.Height, 1.5))
                .ToList();
            PdfExport.Write(dlg.FileName, pages);
            MessageBox.Show($"已导出 PDF（{pages.Count} 页）。", "知墨笔记",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出 PDF 失败：{ex.Message}", "知墨笔记",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string SafeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length == 0 ? "知墨笔记" : name;
    }

    internal static Color ParseColor(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Colors.Black; }
    }

    internal static BitmapImage? ImageFromBase64(string base64)
    {
        if (string.IsNullOrEmpty(base64)) return null;
        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(Convert.FromBase64String(base64));
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
