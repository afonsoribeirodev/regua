using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Regua.Dsp;
using Regua.Model;

namespace Regua.Ui;

/// <summary>Curva do equalizador com pontos que se arrastam.</summary>
public sealed class EqGraph : FrameworkElement
{
    const double Range = 18, FMin = 20, FMax = 20000, Left = 30, Bottom = 22, Top = 8, Right = 10;

    EqCurve? _curve;
    int _selected = -1;
    bool _drag, _moved;
    Point _from;
    Vector _grip;
    double[]? _freqs, _spec, _shown;

    public EqCurve? Curve { get => _curve; set { _curve = value; _selected = value?.Bands.Count > 0 ? Math.Clamp(_selected, 0, value.Bands.Count - 1) : -1; InvalidateVisual(); } }
    public int Selected { get => _selected; set { _selected = value; InvalidateVisual(); } }
    public bool Bypassed { get; set; }

    /// <summary>Corre a alteração dentro do fecho das definições.</summary>
    public Action<Action>? Commit;
    public event Action? SelectionChanged, Edited;

    public EqGraph()
    {
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
    }

    double W => Math.Max(10, ActualWidth - Left - Right);
    double H => Math.Max(10, ActualHeight - Top - Bottom);
    double X(double f) => Left + W * Math.Log(f / FMin) / Math.Log(FMax / FMin);
    double Y(double db) => Top + H / 2 - db / Range * H / 2;
    double F(double x) => FMin * Math.Pow(FMax / FMin, Math.Clamp((x - Left) / W, 0, 1));
    double Db(double y) => Math.Clamp((Top + H / 2 - y) / (H / 2) * Range, -Range, Range);
    Point Dot(EqBand b) => new(X(b.Freq), Y(EqPresets.HasGain(b.Type) ? Math.Clamp(b.Gain, -Range, Range) : 0));

    public void ShowSpectrum(Spectrum? s)
    {
        if (s == null) { if (_shown != null) { _shown = null; InvalidateVisual(); } return; }
        s.Active = true;
        const int n = 90;
        if (_freqs == null)
        {
            _freqs = new double[n]; _spec = new double[n];
            for (int i = 0; i < n; i++) _freqs[i] = FMin * Math.Pow(FMax / FMin, i / (n - 1.0));
        }
        s.Read(_freqs, _spec!, 48000);
        if (_shown == null) { _shown = new double[n]; Array.Fill(_shown, -100); }
        for (int i = 0; i < n; i++)
        {
            // +3 dB por oitava: a música fica visualmente equilibrada em vez de cair sempre para a direita.
            double v = Math.Max(-100, _spec![i] + 3 * Math.Log2(_freqs[i] / 1000));
            _shown[i] = v > _shown[i] ? v : Math.Max(v, _shown[i] - 2.2);
        }
        InvalidateVisual();
    }

    int Hit(Point p)
    {
        int best = -1; double bd = 18;
        if (_curve == null) return -1;
        for (int i = 0; i < _curve.Bands.Count; i++)
        {
            double d = (Dot(_curve.Bands[i]) - p).Length - (i == _selected ? 2 : 0);
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }

    void Change(Action a) { if (Commit != null) Commit(a); else a(); InvalidateVisual(); Edited?.Invoke(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();    // confirma primeiro o que estiver escrito nas caixas da banda anterior
        if (Press(e.GetPosition(this), e.ClickCount)) CaptureMouse();
    }

    public bool Press(Point p, int clicks)
    {
        if (_curve == null) return false;
        int hit = Hit(p);
        if (hit < 0 && clicks == 2 && _curve.Bands.Count < Equalizer.MaxBands)
        {
            var band = new EqBand { Freq = Math.Round(F(p.X)), Gain = Math.Round(Db(p.Y), 1), Q = 1.2 };
            Change(() => _curve.Bands.Add(band));
            hit = _curve.Bands.Count - 1;
        }
        if (hit < 0) return false;
        _selected = hit;
        _drag = true;
        _moved = false;
        _from = p;
        _grip = p - Dot(_curve.Bands[hit]);
        InvalidateVisual();
        SelectionChanged?.Invoke();
        return true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (!_drag) Cursor = Hit(p) >= 0 ? Cursors.Hand : Cursors.Arrow;
        else Drag(p);
    }

    /// <summary>Só mexe na banda depois de o rato andar um pouco: um clique serve para a escolher.</summary>
    public void Drag(Point p)
    {
        if (!_drag || _curve == null || _selected < 0 || _selected >= _curve.Bands.Count) return;
        if (!_moved && (p - _from).Length < 4) return;
        _moved = true;
        p -= _grip;
        var b = _curve.Bands[_selected];
        double f = F(p.X), g = Db(p.Y);
        if (Math.Abs(g) < 0.35) g = 0;
        Change(() =>
        {
            b.Freq = f < 100 ? Math.Round(f, 1) : Math.Round(f);
            if (EqPresets.HasGain(b.Type)) b.Gain = Math.Round(g, 1);
        });
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _drag = false; ReleaseMouseCapture(); }
    protected override void OnLostMouseCapture(MouseEventArgs e) => _drag = false;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_curve == null || _selected < 0) return;
        var b = _curve.Bands[_selected];
        Change(() => b.Q = Math.Round(Math.Clamp(b.Q * (e.Delta > 0 ? 1.12 : 1 / 1.12), 0.1, 20), 2));
        e.Handled = true;
    }

    static readonly Typeface Face = new("Segoe UI");

    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var line = new Pen(Theme.Brush("Line"), 1);
        FormattedText Text(string s, string brush, double size = 12) =>
            new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, Theme.Brush(brush), dpi);

        // Eixo das frequências em forma de régua: traços curtos por unidade, linha inteira por década.
        foreach (double decade in new[] { 10.0, 100, 1000, 10000 })
            for (int k = 1; k < 10; k++)
            {
                double f = decade * k;
                if (f < FMin || f > FMax) continue;
                double x = Math.Round(X(f)) + 0.5;
                dc.DrawLine(line, new Point(x, k == 1 ? Top : Top + H - (k == 5 ? 12 : 7)), new Point(x, Top + H));
            }
        foreach (var (f, s) in new[] { (20.0, "20"), (50, "50"), (100, "100"), (200, "200"), (500, "500"), (1000, "1k"), (2000, "2k"), (5000, "5k"), (10000, "10k"), (20000, "20k") })
        {
            var ft = Text(s, "Soft");
            dc.DrawText(ft, new Point(Math.Min(X(f) - ft.Width / 2, ActualWidth - ft.Width), ActualHeight - ft.Height));
        }
        foreach (int g in new[] { -12, -6, 0, 6, 12 })
        {
            double y = Math.Round(Y(g)) + 0.5;
            dc.DrawLine(line, new Point(Left, y), new Point(Left + W, y));
            var ft = Text(g > 0 ? "+" + g : g.ToString().Replace("-", "−"), "Soft");
            dc.DrawText(ft, new Point(Left - 6 - ft.Width, y - ft.Height / 2));
        }
        if (_curve == null) return;

        if (_shown != null)
        {
            var sg = new StreamGeometry();
            using (var c = sg.Open())
            {
                c.BeginFigure(new Point(Left, Top + H), true, true);
                for (int i = 0; i < _shown.Length; i++)
                    c.LineTo(new Point(X(_freqs![i]), Top + H - H * Math.Clamp((_shown[i] + 84) / 78, 0, 1)), false, true);
                c.LineTo(new Point(Left + W, Top + H), false, false);
            }
            dc.PushOpacity(0.16);
            dc.DrawGeometry(Theme.Brush("Signal"), null, sg);
            dc.Pop();
        }

        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            for (double px = 0; px <= W; px += 1.5)
            {
                var pt = new Point(Left + px, Y(Math.Clamp(Equalizer.ResponseDb(_curve, F(Left + px)), -Range * 1.2, Range * 1.2)));
                if (px == 0) c.BeginFigure(pt, false, false); else c.LineTo(pt, true, true);
            }
        }
        dc.DrawGeometry(null, new Pen(Theme.Brush(Bypassed ? "Faint" : "Ink"), 2) { LineJoin = PenLineJoin.Round }, geo);

        for (int i = 0; i < _curve.Bands.Count; i++)
        {
            if (i == _selected) continue;
            DrawDot(i);
        }
        if (_selected >= 0 && _selected < _curve.Bands.Count) DrawDot(_selected);

        void DrawDot(int i)
        {
            var b = _curve!.Bands[i];
            var p = Dot(b);
            bool sel = i == _selected;
            var fill = Theme.Brush(sel ? "Signal" : b.On ? "Soft" : "Faint");
            if (sel) dc.DrawLine(new Pen(Theme.Brush("Signal"), 1), new Point(p.X, Top), new Point(p.X, Top + H));
            dc.DrawEllipse(fill, new Pen(Theme.Brush("Surface"), 2), p, 10, 10);
            var ft = Text((i + 1).ToString(), "Bg");
            dc.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }
    }
}
