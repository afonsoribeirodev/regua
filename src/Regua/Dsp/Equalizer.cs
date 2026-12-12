using System;
using Regua.Model;

namespace Regua.Dsp;

/// <summary>
/// Equalizador paramétrico estéreo. As alterações deslizam até ao valor novo em
/// alguns milissegundos, para arrastar um ponto na curva não fazer estalidos.
/// </summary>
public sealed class Equalizer
{
    /// <summary>Bandas que a pessoa pode criar; sobram três para graves, médios e agudos.</summary>
    public const int MaxBands = 16;
    const int Slots = MaxBands + 3;
    const int Chunk = 64;

    sealed record Target(Biquad[] Bands, double Gain);

    readonly double _rate;
    readonly Biquad[] _now = Flat();
    readonly double[] _z = new double[Slots * 4];
    volatile Target _target = new(Flat(), 1);
    double _gain = 1;

    public Equalizer(double rate) => _rate = rate;

    static Biquad[] Flat()
    {
        var f = new Biquad[Slots];
        Array.Fill(f, Biquad.Identity);
        return f;
    }

    public void Set(EqCurve? curve)
    {
        var bands = Flat();
        if (curve != null)
            for (int i = 0; i < Math.Min(Slots, curve.Bands.Count); i++)
            {
                var b = curve.Bands[i];
                if (b.On) bands[i] = Biquad.Design(b.Type, b.Freq, b.Gain, b.Q, _rate);
            }
        _target = new Target(bands, Math.Pow(10, (curve?.Preamp ?? 0) / 20));
    }

    public void Process(Span<float> buf)
    {
        var target = _target;
        for (int start = 0; start < buf.Length; start += Chunk * 2)
        {
            var part = buf.Slice(start, Math.Min(Chunk * 2, buf.Length - start));
            double g = _gain;
            _gain += (target.Gain - _gain) * 0.2;
            double step = (_gain - g) / (part.Length / 2);
            for (int i = 0; i < part.Length; i += 2)
            {
                g += step;
                part[i] = (float)(part[i] * g);
                part[i + 1] = (float)(part[i + 1] * g);
            }

            for (int b = 0; b < Slots; b++)
            {
                var t = target.Bands[b];
                _now[b] = _now[b].Near(t) ? t : Biquad.Lerp(_now[b], t, 0.2);
                int z = b * 4;
                if (_now[b] == Biquad.Identity)
                {
                    Array.Clear(_z, z, 4);
                    continue;
                }
                Run(part, _now[b], ref _z[z], ref _z[z + 1], 0);
                Run(part, _now[b], ref _z[z + 2], ref _z[z + 3], 1);
            }
        }
    }

    static void Run(Span<float> p, in Biquad c, ref double z1, ref double z2, int ch)
    {
        double s1 = z1, s2 = z2;
        for (int i = ch; i < p.Length; i += 2)
        {
            double x = p[i], y = c.B0 * x + s1;
            s1 = c.B1 * x - c.A1 * y + s2;
            s2 = c.B2 * x - c.A2 * y;
            p[i] = (float)y;
        }
        // Evita números desnormalizados (muito lentos) quando o som para.
        z1 = Math.Abs(s1) < 1e-20 ? 0 : s1;
        z2 = Math.Abs(s2) < 1e-20 ? 0 : s2;
    }

    public static double ResponseDb(EqCurve curve, double freq, double rate = 48000)
    {
        double sum = curve.Preamp;
        foreach (var b in curve.Bands)
            if (b.On) sum += Biquad.Design(b.Type, b.Freq, b.Gain, b.Q, rate).ResponseDb(freq, rate);
        return sum;
    }
}
