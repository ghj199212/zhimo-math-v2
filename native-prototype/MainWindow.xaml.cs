using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;

namespace ZhimoNative;

public partial class MainWindow : Window
{
    private Color _color = Colors.Black;
    private double _size = 3;
    private bool _marker;

    public MainWindow()
    {
        InitializeComponent();
        Apply();
    }

    private void Apply()
    {
        Ink.EditingMode = InkCanvasEditingMode.Ink;
        Ink.DefaultDrawingAttributes = new DrawingAttributes
        {
            Color = _color,
            Width = _marker ? _size * 6 : _size,
            Height = _marker ? _size * 6 : _size,
            StylusTip = _marker ? StylusTip.Rectangle : StylusTip.Ellipse,
            IsHighlighter = _marker,
            IgnorePressure = false,
            FitToCurve = true,
        };
    }

    private void OnPen(object sender, RoutedEventArgs e) { _marker = false; Apply(); }
    private void OnMarker(object sender, RoutedEventArgs e) { _marker = true; Apply(); }
    private void OnEraser(object sender, RoutedEventArgs e) =>
        Ink.EditingMode = InkCanvasEditingMode.EraseByPoint;
    private void OnBlack(object sender, RoutedEventArgs e) { _color = Colors.Black; Apply(); }
    private void OnRed(object sender, RoutedEventArgs e) { _color = Color.FromRgb(220, 38, 38); Apply(); }
    private void OnBlue(object sender, RoutedEventArgs e) { _color = Color.FromRgb(36, 100, 233); Apply(); }
    private void OnThin(object sender, RoutedEventArgs e) { _size = Math.Max(1, _size - 1); Apply(); }
    private void OnThick(object sender, RoutedEventArgs e) { _size = Math.Min(12, _size + 1); Apply(); }
    private void OnClear(object sender, RoutedEventArgs e) => Ink.Strokes.Clear();
    private void OnUndo(object sender, RoutedEventArgs e)
    {
        if (Ink.Strokes.Count == 0) return;
        Ink.Strokes.RemoveAt(Ink.Strokes.Count - 1);
    }
}
