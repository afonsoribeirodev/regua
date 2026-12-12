using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Regua.Ui;

/// <summary>Potenciómetro com o zero ao meio. Arrasta-se para cima e para baixo; duplo clique volta ao zero.</summary>
public sealed class Knob : Slide
{
    public static readonly DependencyProperty LabelProperty = Reg<Knob, string>(nameof(Label), "");
    public static readonly DependencyProperty DiameterProperty = Reg<Knob, double>(nameof(Diameter), 38);

    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public double Diameter { get => (double)GetValue(DiameterProperty); set => SetValue(DiameterProperty, value); }

    double _lastY, _raw;

    public Knob()
    {
        Minimum = -12; Maximum = 12; SmallChange = 0.5; LargeChange = 3;
        Cursor = Cursors.SizeNS;
        ToolTip = "Arrasta para cima ou para baixo. Duplo clique volta ao normal.";
    }

    double TextSize => Diameter > 50 ? 13.5 : 11;
    protected override Size MeasureOverride(Size s) => new(Math.Min(Diameter, s.Width), Diameter + TextSize + 9);
    protected override double Snap(double v) => Math.Round(v * 2) / 2;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
        if (e.ClickCount == 2) { Move(0); return; }
        CaptureMouse();
        _lastY = e.GetPosition(this).Y; _raw = Value;
        InvalidateVisual();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        double y = e.GetPosition(this).Y;
        _raw = Math.Clamp(_raw + (_lastY - y) * (Maximum - Minimum) / 140, Minimum, Maximum);
        _lastY = y;
        Move(_raw);
    }

    static Point At(Point c, double r, double degrees)
    {
        double a = degrees * Math.PI / 180;
        return new(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
    }

    static void Arc(DrawingContext dc, Pen pen, Point c, double r, double from, double to)
    {
        if (Math.Abs(to - from) < 1) return;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(At(c, r, from), false, false);
            x.ArcTo(At(c, r, to), new Size(r, r), 0, Math.Abs(to - from) > 180, to > from ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        double d = Math.Min(Diameter, ActualWidth - 2), w = d > 50 ? 4 : 3, r = d / 2 - w / 2, angle = -135 + Part * 270;
        var c = new Point(ActualWidth / 2, d / 2);
        bool over = IsMouseOver || IsMouseCaptured;

        Pen P(string brush) => new(Theme.Brush(brush), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        Arc(dc, P("Well"), c, r, -135, 135);
        Arc(dc, P("Signal"), c, r, 0, angle);
        if (ShowFocus) dc.DrawEllipse(null, new Pen(Theme.Brush("Ink"), 1.5), c, r - w, r - w);
        dc.DrawEllipse(Theme.Brush(over ? "Faint" : "Knob"), null, c, r - w - 1, r - w - 1);
        dc.DrawLine(P("Ink"), At(c, (r - w) * 0.45, angle), At(c, r - w - 4, angle));

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText Write(string s) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), TextSize,
            Theme.Brush(Value == 0 ? "Soft" : "Ink"), null, TextFormattingMode.Display, dpi);
        var t = Write(over || ShowFocus ? Text(Value) : Label);
        // O mesmo corte para os três, para não ficar um por extenso e outro abreviado.
        if (ActualWidth < 41 && !over && !ShowFocus && Label.Length > 3) t = Write(Label[..3]);
        dc.DrawText(t, new Point(Math.Round(c.X - t.Width / 2), d + 2));
    }

    static string Text(double v) => v == 0 ? "0" : v > 0 ? $"+{v:0.#}" : $"−{-v:0.#}";
}
