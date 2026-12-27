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
        Paper.Paper = page.Paper;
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
            Store.Save(_note);
            SaveStateText.Text = $"已保存 {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            SaveStateText.Text = "保存失败";
            MessageBox.Show($"保存失败：{ex.Message}", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnPageSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPageSelection || _note == null) return;
        int idx = PageList.SelectedIndex;
        if (idx >= 0 && idx != _pageIndex) LoadPage(idx);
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
        });
        RebuildThumbs();
        LoadPage(_pageIndex + 1, syncPrevious: false);
        ScheduleSave();
    }

    private void OnDuplicatePage(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        SyncCurrentPageToData();
        _note.Pages.Insert(_pageIndex + 1, CurrentPage.Clone());
        RebuildThumbs();
        LoadPage(_pageIndex + 1, syncPrevious: false);
        ScheduleSave();
    }

    private void OnDeletePage(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        if (_note.Pages.Count <= 1)
        {
            MessageBox.Show("至少保留一页。", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        SyncCurrentPageToData();
        var page = CurrentPage;
        bool hasContent = page.StrokesIsf.Length > 0 || page.Elements.Count > 0;
        if (hasContent &&
            MessageBox.Show("确定删除当前页吗？", "知墨数学",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        _note.Pages.RemoveAt(_pageIndex);
        RebuildThumbs();
        LoadPage(Math.Min(_pageIndex, _note.Pages.Count - 1), syncPrevious: false);
        ScheduleSave();
    }

    private void OnTemplateMenu(object sender, RoutedEventArgs e)
    {
        TemplatePopup.PlacementTarget = BtnTemplate;
        TemplatePopup.IsOpen = true;
    }

    private void OnTemplatePick(object sender, RoutedEventArgs e)
    {
        if (_note == null || sender is not Button { Tag: string paper }) return;
        CurrentPage.Paper = paper;
        Paper.Paper = paper;
        TemplatePopup.IsOpen = false;
        ScheduleSave();
    }

    private void OnToggleOrientation(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        SyncCurrentPageToData();
        var page = CurrentPage;
        (page.Width, page.Height) = (page.Height, page.Width);
        PageGrid.Width = page.Width;
        PageGrid.Height = page.Height;
        FitPage();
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
        var visual = BuildPageVisual(page);
        double scale = 220 / page.Width;
        _thumbs[index].Thumb = RenderVisual(visual, page.Width, page.Height, scale);
        _thumbs[index].Label = $"第 {index + 1} 页";
    }

    // ---------------- 缩放与平移 ----------------

    private void ApplyZoom()
    {
        PageGrid.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        ZoomText.Text = $"{Math.Round(_zoom * 100)}%";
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
    private Grid BuildPageVisual(PageData page)
    {
        var grid = new Grid { Width = page.Width, Height = page.Height, Background = Brushes.White };
        grid.Children.Add(new PaperBackground { Paper = page.Paper });

        var canvas = new Canvas();
        foreach (var el in page.Elements)
        {
            FrameworkElement? visual = null;
            if (el.Kind == "image")
            {
                var bmp = ImageFromBase64(el.ImageBase64);
                if (bmp != null)
                    visual = new Image { Source = bmp, Width = el.W, Height = el.H, Stretch = Stretch.Fill };
            }
            else
            {
                visual = new TextBlock
                {
                    Text = el.Text,
                    FontSize = el.FontSize,
                    Foreground = new SolidColorBrush(ParseColor(el.Color)),
                    TextWrapping = TextWrapping.Wrap,
                    Width = el.W,
                    Height = el.H,
                    FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, sans-serif"),
                };
            }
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
                InkCodec.FromBase64(page.StrokesIsf).Select(s => s.Clone())),
        };
        grid.Children.Add(ink);

        grid.Measure(new Size(page.Width, page.Height));
        grid.Arrange(new Rect(0, 0, page.Width, page.Height));
        grid.UpdateLayout();
        return grid;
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
        SyncCurrentPageToData();
        var dlg = new SaveFileDialog
        {
            Filter = "PNG 图片|*.png",
            FileName = $"{SafeFileName(_note.Title)}-第{_pageIndex + 1}页.png",
        };
        if (dlg.ShowDialog(this) != true) return;
        var page = CurrentPage;
        var bmp = RenderVisual(BuildPageVisual(page), page.Width, page.Height, 2);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = new FileStream(dlg.FileName, FileMode.Create);
        encoder.Save(fs);
        MessageBox.Show("已导出 PNG。", "知墨数学", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnExportPdf(object sender, RoutedEventArgs e)
    {
        if (_note == null) return;
        SyncCurrentPageToData();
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
            MessageBox.Show($"已导出 PDF（{pages.Count} 页）。", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导出 PDF 失败：{ex.Message}", "知墨数学",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static string SafeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length == 0 ? "知墨数学" : name;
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
