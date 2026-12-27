using System;
using Microsoft.UI;
using Microsoft.UI.Input.Inking;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Core;

namespace ZhimoNative;

public sealed partial class MainWindow : Window
{
    private Color _color = Colors.Black;
    private double _size = 3;
    private bool _marker;

    public MainWindow()
    {
        InitializeComponent();
        Ink.InkPresenter.InputDeviceTypes =
            CoreInputDeviceTypes.Pen | CoreInputDeviceTypes.Touch | CoreInputDeviceTypes.Mouse;
        Apply();
    }

    private void Apply()
    {
        Ink.InkPresenter.InputProcessingConfiguration.Mode = InkInputProcessingMode.Inking;
        var attr = new InkDrawingAttributes
        {
            Color = _color,
            Size = new Size(_marker ? _size * 6 : _size, _marker ? _size * 6 : _size),
            PenTip = _marker ? PenTipShape.Rectangle : PenTipShape.Circle,
            DrawAsHighlighter = _marker,
            IgnorePressure = false,
            FitToCurve = true,
        };
        Ink.InkPresenter.UpdateDefaultDrawingAttributes(attr);
    }

    private void OnPen(object sender, RoutedEventArgs e) { _marker = false; Apply(); }
    private void OnMarker(object sender, RoutedEventArgs e) { _marker = true; Apply(); }
    private void OnEraser(object sender, RoutedEventArgs e) =>
        Ink.InkPresenter.InputProcessingConfiguration.Mode = InkInputProcessingMode.Erasing;
    private void OnBlack(object sender, RoutedEventArgs e) { _color = Colors.Black; Apply(); }
    private void OnRed(object sender, RoutedEventArgs e) { _color = Color.FromArgb(255, 220, 38, 38); Apply(); }
    private void OnBlue(object sender, RoutedEventArgs e) { _color = Color.FromArgb(255, 36, 100, 233); Apply(); }
    private void OnThin(object sender, RoutedEventArgs e) { _size = Math.Max(1, _size - 1); Apply(); }
    private void OnThick(object sender, RoutedEventArgs e) { _size = Math.Min(12, _size + 1); Apply(); }
    private void OnClear(object sender, RoutedEventArgs e) => Ink.InkPresenter.StrokeContainer.Clear();
    private void OnUndo(object sender, RoutedEventArgs e)
    {
        var strokes = Ink.InkPresenter.StrokeContainer.GetStrokes();
        if (strokes.Count == 0) return;
        strokes[strokes.Count - 1].Selected = true;
        Ink.InkPresenter.StrokeContainer.DeleteSelected();
    }
}
