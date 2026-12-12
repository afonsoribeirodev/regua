using System.Windows;
using System.Windows.Media;

namespace Regua.Ui;

/// <summary>Cores da app, num só sítio.</summary>
public static class Theme
{
    static readonly (string Key, string Hex)[] Palette =
    {
        ("Bg", "#17181B"), ("Surface", "#1F2125"), ("Press", "#2A2C32"), ("Line", "#2C2E34"), ("Faint", "#4A4D56"),
        ("Soft", "#9DA0A8"), ("Ink", "#F2F2F3"), ("Signal", "#6C98FF"), ("SignalDim", "#3D5490"), ("InkDim", "#6A6D76"), ("Alert", "#FF7A70"),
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

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
