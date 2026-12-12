using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace Regua.Ui;

/// <summary>Desenha um dos SVG de Assets/icones com a cor do texto à volta.</summary>
public sealed class SvgIcon : FrameworkElement
{
    const double Box = 24, Stroke = 1.75;
    static readonly Dictionary<string, Geometry> Cache = new();

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(SvgIcon),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(SvgIcon),
        new FrameworkPropertyMetadata(18.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(SvgIcon),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size available) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Kind)) return;
        dc.PushTransform(new ScaleTransform(Size / Box, Size / Box));
        dc.DrawGeometry(null, MakePen(Foreground), Load(Kind));
        dc.Pop();
    }

    static Pen MakePen(Brush b) => new(b, Stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    public static ImageSource Image(string kind, string brush)
    {
        var group = new DrawingGroup();
        // O quadrado transparente mantém a margem original do desenho.
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, Box, Box))));
        group.Children.Add(new GeometryDrawing(null, MakePen(Theme.Brush(brush)), Load(kind)));
        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    static Geometry Load(string kind)
    {
        if (Cache.TryGetValue(kind, out var g)) return g;
        using var s = Application.GetResourceStream(new Uri($"pack://application:,,,/Regua;component/Assets/icones/{kind}.svg")).Stream;
        return Cache[kind] = Parse(XDocument.Load(s));
    }

    /// <summary>Lê as formas que os nossos ícones usam: path, circle e rect.</summary>
    public static Geometry Parse(XDocument svg)
    {
        var group = new GeometryGroup();
        foreach (var e in svg.Root!.Elements())
        {
            double N(string a) => double.Parse(e.Attribute(a)?.Value ?? "0", CultureInfo.InvariantCulture);
            group.Children.Add(e.Name.LocalName switch
            {
                "path" => Geometry.Parse(e.Attribute("d")!.Value),
                "circle" => new EllipseGeometry(new Point(N("cx"), N("cy")), N("r"), N("r")),
                "rect" => new RectangleGeometry(new Rect(N("x"), N("y"), N("width"), N("height")), N("rx"), N("rx")),
                _ => throw new NotSupportedException(e.Name.LocalName),
            });
        }
        group.Freeze();
        return group;
    }
}

/// <summary>Ícone original de uma aplicação, em boa resolução.</summary>
static class AppIcon
{
    [StructLayout(LayoutKind.Sequential)] struct SizeI { public int W, H; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { [PreserveSig] int GetImage(SizeI size, int flags, out IntPtr bitmap); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, in Guid iid, out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    public static ImageSource? Load(string path)
    {
        const int size = 64, iconOnly = 4;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var item) < 0) return null;
        if (item.GetImage(new SizeI { W = size, H = size }, iconOnly, out var h) < 0) return null;
        try
        {
            var img = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            img.Freeze();
            return img;
        }
        finally { DeleteObject(h); Marshal.ReleaseComObject(item); }
    }
}
