using System.Windows;
using System.Windows.Media;

namespace Regua.Ui;

/// <summary>Cores da app, num só sítio.</summary>
public static class Theme
{
    static readonly (string Key, string Hex)[] Palette =
    {
        ("Bg", "#171B20"), ("Surface", "#252B33"), ("Press", "#303844"), ("Well", "#12161B"), ("Knob", "#3A4452"), ("Line", "#303844"), ("Faint", "#4A5563"),
        ("Soft", "#A3AEBB"), ("Ink", "#E1E7EE"), ("Bright", "#FFFFFF"), ("InkDim", "#6B7684"),
        ("Signal", "#53D678"), ("SignalDim", "#2B7A46"), ("OnSignal", "#07290F"), ("Warm", "#F5C542"), ("Alert", "#FF6B5C"), ("OnAlert", "#350500"),
    };

    public static void Start()
    {
        foreach (var (key, hex) in Palette)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            Application.Current.Resources[key] = b;
        }
    }

    public static Brush Brush(string key) => Application.Current?.Resources[key] as Brush ?? Brushes.Gray;
}
