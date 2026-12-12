using System;

namespace Regua.Ui;

/// <summary>Reparte a largura da janela pelas tiras, para a mesa caber sempre inteira.</summary>
public readonly record struct StripLayout(double App, double Output, double Mic, double General)
{
    /// <summary>Espaço depois de cada tira e, a somar, antes de cada grupo.</summary>
    public const double Gap = 5, GroupGap = 12;
    /// <summary>Largura do aviso que aparece quando não há aplicações.</summary>
    public const double Empty = 150;

    static readonly StripLayout Min = new(72, 116, 92, 96), Normal = new(92, 142, 104, 112), Max = new(124, 180, 132, 144);

    public double Total(int apps, int outputs) =>
        (apps == 0 ? Empty : apps * (App + Gap)) + outputs * (Output + Gap) + Mic + General + 2 * Gap + 3 * GroupGap;

    public static double Smallest(int apps, int outputs) => Min.Total(apps, outputs);

    public static StripLayout Fit(double width, int apps, int outputs)
    {
        double min = Min.Total(apps, outputs), normal = Normal.Total(apps, outputs), max = Max.Total(apps, outputs);
        if (width <= min) return Min;
        if (width >= max) return Max;
        return width < normal ? Between(Min, Normal, (width - min) / (normal - min)) : Between(Normal, Max, (width - normal) / (max - normal));
    }

    static StripLayout Between(StripLayout a, StripLayout b, double t)
    {
        double L(double x, double y) => Math.Floor(x + (y - x) * t);
        return new(L(a.App, b.App), L(a.Output, b.Output), L(a.Mic, b.Mic), L(a.General, b.General));
    }
}
