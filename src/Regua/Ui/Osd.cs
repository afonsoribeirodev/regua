using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Regua.Ui;

/// <summary>Aviso curto no ecrã depois de um atalho. Não rouba o foco nem apanha cliques.</summary>
sealed class Osd : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

    readonly TextBlock _text = new() { FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _mark = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 13, 0) };
    readonly Border _box;
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(1.5) };

    public Osd()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        _box = new Border
        {
            CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 12, 22, 13), BorderThickness = new Thickness(1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _mark, _text } },
        };
        Content = _box;
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
        SizeChanged += (_, _) => Place();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);   // transparente a cliques, fora do Alt+Tab, sem ativar
        };
    }

    void Place()
    {
        var a = SystemParameters.WorkArea;
        Left = a.Left + (a.Width - ActualWidth) / 2;
        Top = a.Bottom - ActualHeight - 40;
    }

    public void Say(string text, bool alert)
    {
        _box.Background = Theme.Brush("Surface");
        _box.BorderBrush = Theme.Brush("Faint");
        _text.Foreground = Theme.Brush("Ink");
        _text.Text = text;
        _mark.Background = Theme.Brush(alert ? "Alert" : "Signal");
        Show();
        Place();
        _hide.Stop();
        _hide.Start();
    }
}
