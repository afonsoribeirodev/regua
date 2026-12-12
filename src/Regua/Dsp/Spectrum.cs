using System;

namespace Regua.Dsp;

/// <summary>Guarda o som mais recente e calcula o espectro quando o editor o pede.</summary>
public sealed class Spectrum
{
    const int N = 4096;
    readonly float[] _ring = new float[N];
    int _pos;
    public volatile bool Active;

    public void Feed(ReadOnlySpan<float> stereo)
    {
        if (!Active) return;
        int p = _pos;
        for (int i = 0; i < stereo.Length; i += 2)
        {
            _ring[p] = (stereo[i] + stereo[i + 1]) * 0.5f;
            p = (p + 1) & (N - 1);
        }
        _pos = p;
    }

    /// <summary>Nível em dB em cada uma das frequências pedidas.</summary>
    public void Read(double[] freqs, double[] db, double rate)
    {
        var re = new double[N];
        var im = new double[N];
        int start = _pos;
        for (int i = 0; i < N; i++)
            re[i] = _ring[(start + i) & (N - 1)] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));
        Fft(re, im);
        for (int k = 0; k < freqs.Length; k++)
        {
            double f0 = k == 0 ? freqs[0] : Math.Sqrt(freqs[k - 1] * freqs[k]);
            double f1 = k == freqs.Length - 1 ? freqs[k] : Math.Sqrt(freqs[k] * freqs[k + 1]);
            int a = Math.Clamp((int)(f0 / rate * N), 1, N / 2 - 1);
            int b = Math.Clamp((int)Math.Ceiling(f1 / rate * N), a, N / 2 - 1);
            double max = 0;
            for (int i = a; i <= b; i++) max = Math.Max(max, re[i] * re[i] + im[i] * im[i]);
            db[k] = 10 * Math.Log10(max / (N * (double)N / 16) + 1e-12);
        }
    }

    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int u = i + k, v = u + len / 2;
                    double tr = re[v] * cr - im[v] * ci, ti = re[v] * ci + im[v] * cr;
                    re[v] = re[u] - tr; im[v] = im[u] - ti;
                    re[u] += tr; im[u] += ti;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
