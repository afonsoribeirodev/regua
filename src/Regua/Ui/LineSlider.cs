using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Regua.Ui;

/// <summary>
/// Volume numa linha fina. O preenchimento vai até ao volume e a parte viva
/// dele mostra o som: chega ao botão quando o sinal está no máximo.
/// </summary>
public sealed class LineSlider : Slide
{
    public static readonly DependencyProperty LevelProperty = Reg<LineSlider, double>(nameof(Level), 0);
    public static readonly DependencyProperty MutedProperty = Reg<LineSlider, bool>(nameof(Muted), false);
    public static readonly DependencyProperty LargeProperty = Reg<LineSlider, bool>(nameof(Large), false);
    public static readonly DependencyProperty AccentProperty = Reg<LineSlider, bool>(nameof(Accent), false);
    public static readonly DependencyProperty CenteredProperty = Reg<LineSlider, bool>(nameof(Centered), false);

    /// <summary>Pico do som, de 0 a 1 em amplitude.</summary>
    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public bool Muted { get => (bool)GetValue(MutedProperty); set => SetValue(MutedProperty, value); }
    public bool Large { get => (bool)GetValue(LargeProperty); set => SetValue(LargeProperty, value); }
    public bool Accent { get => (bool)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public bool Centered { get => (bool)GetValue(CenteredProperty); set => SetValue(CenteredProperty, value); }

    // Nas Definições a roda serve para descer a página.
    protected override bool WheelNeedsClick => true;

    double Radius => Large ? 10 : 7;

    public LineSlider() => Cursor = Cursors.Hand;

    void FromMouse(MouseEventArgs e)
    {
        double t = (e.GetPosition(this).X - Radius) / Math.Max(1, ActualWidth - Radius * 2);
        double v = Minimum + t * (Maximum - Minimum);
        if (Centered && Math.Abs(t - 0.5) < 0.03) v = (Minimum + Maximum) / 2;
        Move(v);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); CaptureMouse(); FromMouse(e); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) FromMouse(e); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, r = Radius, span = w - r * 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (span < 10) return;
        double t = Part, x = r + span * t, y = h / 2, thick = Large ? 6 : 4;
        bool dead = Muted || !IsEnabled;

        void Line(string brush, double from, double to)
        {
            if (to - from < 0.5) return;
            dc.DrawRoundedRectangle(Theme.Brush(brush), null, new Rect(from, y - thick / 2, to - from, thick), thick / 2, thick / 2);
        }

        Line("Press", r, r + span);
        if (Centered) Line("InkDim", Math.Min(x, w / 2), Math.Max(x, w / 2));
        else
        {
            Line(dead ? "Faint" : Accent ? "SignalDim" : "InkDim", r, x);
            double meter = dead ? 0 : Meter(Level);
            Line(Accent ? "Signal" : "Ink", r, r + (x - r) * meter);
        }
        if (ShowFocus) dc.DrawEllipse(null, new Pen(Theme.Brush("Ink"), 2), new Point(x, y), r + 3, r + 3);
        double grow = IsMouseOver || IsMouseCaptured ? 1 : 0;
        dc.DrawEllipse(Theme.Brush(dead ? "InkDim" : "Ink"), null, new Point(x, y), r - 1 + grow, r - 1 + grow);
    }
}
