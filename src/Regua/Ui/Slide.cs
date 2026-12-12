using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Regua.Ui;

/// <summary>O que a linha, o fader e o potenciómetro têm em comum: teclado, roda do rato e leitores de ecrã.</summary>
public abstract class Slide : RangeBase
{
    /// <summary>Só dispara quando é a pessoa a mexer, nunca quando o valor vem do Windows.</summary>
    public event Action<Slide, double>? Moved;

    protected Slide()
    {
        Maximum = 1; SmallChange = 0.01; LargeChange = 0.1;
        Focusable = true;
        FocusVisualStyle = null;
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    protected static DependencyProperty Reg<TOwner, T>(string name, T def) => DependencyProperty.Register(name, typeof(T), typeof(TOwner),
        new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender));

    bool _byKeyboard;
    int _wheel;
    /// <summary>O contorno só serve a quem anda com o teclado; com o rato fica escondido.</summary>
    protected bool ShowFocus => IsKeyboardFocused && _byKeyboard;
    /// <summary>A roda mexe no controlo que está debaixo do rato, sem ser preciso clicar antes.</summary>
    protected virtual bool WheelNeedsClick => false;
    protected double Part => (Value - Minimum) / (Maximum - Minimum);

    /// <summary>De um pico em amplitude para a parte do medidor a acender, numa escala de 54 dB.</summary>
    protected static double Meter(double level) => level > 1e-5 ? Math.Clamp((20 * Math.Log10(level) + 54) / 54, 0, 1) : 0;

    protected override void OnValueChanged(double o, double n) { base.OnValueChanged(o, n); InvalidateVisual(); }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); _byKeyboard = Keyboard.IsKeyDown(Key.Tab); InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
    protected override void OnLostMouseCapture(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected virtual double Snap(double v) => Math.Round(v, 3);

    internal void Move(double v)
    {
        v = Math.Clamp(Snap(v), Minimum, Maximum);
        if (Math.Abs(v - Value) < 1e-6) return;
        SetCurrentValue(ValueProperty, v);
        Moved?.Invoke(this, v);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e) { base.OnPreviewMouseDown(e); _byKeyboard = false; InvalidateVisual(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!IsEnabled || (WheelNeedsClick && !IsKeyboardFocused)) return;
        e.Handled = true;
        // Um toque da roda vale 120; os touchpads mandam valores pequenos, que se vão juntando.
        _wheel += e.Delta;
        int steps = _wheel / 60;
        _wheel -= steps * 60;
        if (steps != 0) Move(Value + steps * SmallChange);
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
        _byKeyboard = true;
        InvalidateVisual();
        Move(v.Value);
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer : RangeBaseAutomationPeer, IRangeValueProvider
    {
        readonly Slide _s;
        public Peer(Slide s) : base(s) => _s = s;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetClassNameCore() => _s.GetType().Name;
        void IRangeValueProvider.SetValue(double v)
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            _s.Move(v);
        }
    }
}
