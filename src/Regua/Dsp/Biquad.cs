using System;

namespace Regua.Dsp;

public enum FilterType { Peak, LowShelf, HighShelf, LowCut, HighCut, Notch }

/// <summary>Coeficientes de um filtro de 2.ª ordem, já normalizados por a0 (fórmulas RBJ).</summary>
public readonly record struct Biquad(double B0, double B1, double B2, double A1, double A2)
{
    public static readonly Biquad Identity = new(1, 0, 0, 0, 0);

    public static Biquad Design(FilterType type, double freq, double gainDb, double q, double rate)
    {
        freq = Math.Clamp(freq, 10, rate * 0.49);
        q = Math.Clamp(q, 0.1, 40);
        double a = Math.Pow(10, gainDb / 40);
        double w = 2 * Math.PI * freq / rate;
        double cos = Math.Cos(w), alpha = Math.Sin(w) / (2 * q);
        double s = 2 * Math.Sqrt(a) * alpha;

        double b0, b1, b2, a0, a1, a2;
        switch (type)
        {
            case FilterType.Peak:
                b0 = 1 + alpha * a; b1 = -2 * cos; b2 = 1 - alpha * a;
                a0 = 1 + alpha / a; a1 = -2 * cos; a2 = 1 - alpha / a;
                break;
            case FilterType.LowShelf:
                b0 = a * (a + 1 - (a - 1) * cos + s); b1 = 2 * a * (a - 1 - (a + 1) * cos); b2 = a * (a + 1 - (a - 1) * cos - s);
                a0 = a + 1 + (a - 1) * cos + s; a1 = -2 * (a - 1 + (a + 1) * cos); a2 = a + 1 + (a - 1) * cos - s;
                break;
            case FilterType.HighShelf:
                b0 = a * (a + 1 + (a - 1) * cos + s); b1 = -2 * a * (a - 1 + (a + 1) * cos); b2 = a * (a + 1 + (a - 1) * cos - s);
                a0 = a + 1 - (a - 1) * cos + s; a1 = 2 * (a - 1 - (a + 1) * cos); a2 = a + 1 - (a - 1) * cos - s;
                break;
            case FilterType.LowCut:
                b0 = (1 + cos) / 2; b1 = -(1 + cos); b2 = b0;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
            case FilterType.HighCut:
                b0 = (1 - cos) / 2; b1 = 1 - cos; b2 = b0;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
            default:
                b0 = 1; b1 = -2 * cos; b2 = 1;
                a0 = 1 + alpha; a1 = -2 * cos; a2 = 1 - alpha;
                break;
        }
        return new Biquad(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }

    /// <summary>Ganho em dB à frequência dada.</summary>
    public double ResponseDb(double freq, double rate)
    {
        double phi = Math.Pow(Math.Sin(Math.PI * freq / rate), 2);
        double b = B0 + B1 + B2, a = 1 + A1 + A2;
        double num = b * b - 4 * (B0 * B1 + 4 * B0 * B2 + B1 * B2) * phi + 16 * B0 * B2 * phi * phi;
        double den = a * a - 4 * (A1 + 4 * A2 + A1 * A2) * phi + 16 * A2 * phi * phi;
        return 10 * Math.Log10(Math.Max(num, 1e-12) / Math.Max(den, 1e-12));
    }

    public static Biquad Lerp(in Biquad x, in Biquad y, double t) => new(
        x.B0 + (y.B0 - x.B0) * t, x.B1 + (y.B1 - x.B1) * t, x.B2 + (y.B2 - x.B2) * t,
        x.A1 + (y.A1 - x.A1) * t, x.A2 + (y.A2 - x.A2) * t);

    public bool Near(in Biquad o) =>
        Math.Abs(B0 - o.B0) + Math.Abs(B1 - o.B1) + Math.Abs(B2 - o.B2) + Math.Abs(A1 - o.A1) + Math.Abs(A2 - o.A2) < 1e-7;
}
