using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Regua.Ui;

/// <summary>Fader vertical de mesa de som, com a coluna de luzes ao lado.</summary>
public sealed class Fader : Slide
{
    public static readonly DependencyProperty LevelProperty = Reg<Fader, double>(nameof(Level), 0);
    public static readonly DependencyProperty MutedProperty = Reg<Fader, bool>(nameof(Muted), false);

    /// <summary>Pico do som, de 0 a 1 em amplitude.</summary>
    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public bool Muted { get => (bool)GetValue(MutedProperty); set => SetValue(MutedProperty, value); }

    const double CapW = 36, CapH = 20, LedW = 11, Gap = 13, Total = CapW + Gap + LedW;
    double _grab;

    public Fader() => Cursor = Cursors.SizeNS;

    double Left => Math.Round((ActualWidth - Total) / 2);
    double Span => Math.Max(1, ActualHeight - CapH);
    double CapY => CapH / 2 + Span * (1 - Part);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus(); CaptureMouse();
        double y = e.GetPosition(this).Y;
        // Quem agarra a pega não a faz saltar; um clique fora leva-a até lá.
        _grab = Math.Abs(y - CapY) <= CapH / 2 ? y - CapY : 0;
        FromMouse(y);
        InvalidateVisual();
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) FromMouse(e.GetPosition(this).Y); }
    void FromMouse(double y) => Move(Minimum + (1 - (y - _grab - CapH / 2) / Span) * (Maximum - Minimum));

    protected override void OnRender(DrawingContext dc)
    {
        double h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, h));
        if (h < 60) return;
        double x = Left, mid = x + CapW / 2, y = Math.Round(CapY);
        bool dead = Muted || !IsEnabled;

        for (int i = 0; i <= 10; i++)
        {
            double ty = Math.Round(CapH / 2 + Span * i / 10), len = i % 5 == 0 ? 10 : 6;
            dc.DrawRectangle(Theme.Brush("Faint"), null, new Rect(mid - 5 - len, ty, len, 1));
            dc.DrawRectangle(Theme.Brush("Faint"), null, new Rect(mid + 5, ty, len, 1));
        }
        dc.DrawRoundedRectangle(Theme.Brush("Well"), null, new Rect(mid - 2.5, CapH / 2, 5, Span), 2.5, 2.5);

        // Luzes: verde, amarelo nos últimos 6 dB e vermelho só mesmo no limite.
        double top = CapH / 2, lx = x + CapW + Gap;
        int count = Math.Clamp((int)(Span / 7), 12, 54);
        double step = Span / count, lit = dead ? 0 : Meter(Level) * Part * count;
        for (int i = 0; i < count; i++)
        {
            double db = (i + 1.0) / count * 54 - 54;
            string on = db > -1 ? "Alert" : db > -6 ? "Warm" : "Signal";
            dc.DrawRectangle(Theme.Brush(i + 0.5 < lit ? on : "Well"), null, new Rect(lx, top + Span - (i + 1) * step + 1, LedW, step - 2));
        }

        var cap = new Rect(x, y - CapH / 2, CapW, CapH);
        if (ShowFocus) dc.DrawRoundedRectangle(null, new Pen(Theme.Brush("Ink"), 2), Rect.Inflate(cap, 3, 3), 6, 6);
        dc.DrawRoundedRectangle(Theme.Brush(dead ? "InkDim" : IsMouseOver || IsMouseCaptured ? "Bright" : "Ink"), null, cap, 4, 4);
        dc.DrawRectangle(Theme.Brush("Surface"), null, new Rect(x + 4, y - 1, CapW - 8, 2));
    }
}
