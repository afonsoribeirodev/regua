using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Regua.Ui;

/// <summary>
/// Volume numa linha fina. O preenchimento vai até ao volume e a parte viva
/// dele mostra o som: chega ao botão quando o sinal está no máximo.
/// </summary>
public sealed class LineSlider : RangeBase
{
    public static readonly DependencyProperty LevelProperty = Reg(nameof(Level), 0.0);
    public static readonly DependencyProperty MutedProperty = Reg(nameof(Muted), false);
    public static readonly DependencyProperty LargeProperty = Reg(nameof(Large), false);
    public static readonly DependencyProperty AccentProperty = Reg(nameof(Accent), false);
    public static readonly DependencyProperty CenteredProperty = Reg(nameof(Centered), false);

    static DependencyProperty Reg<T>(string name, T def) => DependencyProperty.Register(name, typeof(T), typeof(LineSlider),
        new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Pico do som, de 0 a 1 em amplitude.</summary>
    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public bool Muted { get => (bool)GetValue(MutedProperty); set => SetValue(MutedProperty, value); }
    public bool Large { get => (bool)GetValue(LargeProperty); set => SetValue(LargeProperty, value); }
    public bool Accent { get => (bool)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public bool Centered { get => (bool)GetValue(CenteredProperty); set => SetValue(CenteredProperty, value); }

    /// <summary>Só dispara quando é a pessoa a mexer, nunca quando o valor vem do Windows.</summary>
    public event Action<LineSlider, double>? Moved;

    double Radius => Large ? 10 : 7;

    public LineSlider()
    {
        Maximum = 1; SmallChange = 0.01; LargeChange = 0.1;
        Focusable = true;
        Cursor = Cursors.Hand;
        FocusVisualStyle = null;
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    protected override void OnValueChanged(double o, double n) { base.OnValueChanged(o, n); InvalidateVisual(); }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    internal void Move(double v)
    {
        v = Math.Clamp(Math.Round(v, 3), Minimum, Maximum);
        if (Math.Abs(v - Value) < 1e-6) return;
        SetCurrentValue(ValueProperty, v);
        Moved?.Invoke(this, v);
    }

    void FromMouse(MouseEventArgs e)
    {
        double t = (e.GetPosition(this).X - Radius) / Math.Max(1, ActualWidth - Radius * 2);
        double v = Minimum + t * (Maximum - Minimum);
        if (Centered && Math.Abs(t - 0.5) < 0.03) v = (Minimum + Maximum) / 2;
        Move(v);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); CaptureMouse(); FromMouse(e); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) FromMouse(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        // Só depois de um clique, para não estragar volumes ao percorrer a lista.
        if (!IsKeyboardFocused) return;
        Move(Value + Math.Sign(e.Delta) * SmallChange * 2);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double? v = e.Key switch
        {
            Key.Right or Key.Up => Value + SmallChange, Key.Left or Key.Down => Value - SmallChange,
            Key.PageUp => Value + LargeChange, Key.PageDown => Value - LargeChange,
            Key.Home => Minimum, Key.End => Maximum, _ => null,
        };
        if (v == null) return;
        Move(v.Value);
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, r = Radius, span = w - r * 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (span < 10) return;
        double t = (Value - Minimum) / (Maximum - Minimum), x = r + span * t, y = h / 2, thick = Large ? 6 : 4;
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
            double db = Level > 1e-5 ? 20 * Math.Log10(Level) : -100;
            double meter = dead ? 0 : Math.Clamp((db + 54) / 54, 0, 1);
            Line(Accent ? "Signal" : "Ink", r, r + (x - r) * meter);
        }
        bool key = IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        if (key) dc.DrawEllipse(null, new Pen(Theme.Brush("Ink"), 2), new Point(x, y), r + 3, r + 3);
        double grow = IsMouseOver || IsMouseCaptured ? 1 : 0;
        dc.DrawEllipse(Theme.Brush(dead ? "InkDim" : "Ink"), null, new Point(x, y), r - 1 + grow, r - 1 + grow);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer : RangeBaseAutomationPeer, IRangeValueProvider
    {
        readonly LineSlider _s;
        public Peer(LineSlider s) : base(s) => _s = s;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetClassNameCore() => nameof(LineSlider);
        void IRangeValueProvider.SetValue(double v)
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            _s.Move(v);
        }
    }
}
