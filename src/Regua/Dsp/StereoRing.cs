using System;
using System.Threading;

namespace Regua.Dsp;

/// <summary>
/// Fila estéreo entre quem captura e quem reproduz, com reamostragem fina.
/// Cada placa de som tem o seu relógio: sem isto, duas saídas ao mesmo tempo
/// acabariam por se afastar e fazer falhas ao fim de alguns minutos.
/// Um só escritor e um só leitor, sem bloqueios.
/// </summary>
public sealed class StereoRing
{
    const int Size = 1 << 16, Mask = Size - 1;
    const int Taps = 32, Phases = 512, FadeLength = 480;
    static readonly float[] Kernel = BuildKernel();

    readonly float[] _data = new float[Size * 2];
    long _write, _read;
    double _frac, _smooth, _ratio = 1;
    bool _primed;
    int _fade, _target = 1440, _extra, _appliedTarget;

    public int Underruns { get; private set; }
    public double Ratio => _ratio;

    /// <summary>Atraso pretendido em amostras: folga de segurança mais o atraso pedido.</summary>
    public int Target
    {
        get => Volatile.Read(ref _target) + _extra;
        set => Volatile.Write(ref _target, Math.Clamp(value, 256, Size - 16000));
    }

    static float[] BuildKernel()
    {
        var k = new float[(Phases + 1) * Taps];
        const double cutoff = 0.97, beta = 8.5;
        for (int p = 0; p <= Phases; p++)
        {
            double frac = (double)p / Phases, sum = 0;
            for (int t = 0; t < Taps; t++)
            {
                double x = t - (Taps / 2 - 1) - frac;
                double sinc = Math.Abs(x) < 1e-9 ? cutoff : Math.Sin(Math.PI * x * cutoff) / (Math.PI * x);
                double n = x / (Taps / 2.0);
                double win = Math.Abs(n) >= 1 ? 0 : Bessel(beta * Math.Sqrt(1 - n * n)) / Bessel(beta);
                k[p * Taps + t] = (float)(sinc * win);
                sum += sinc * win;
            }
            for (int t = 0; t < Taps; t++) k[p * Taps + t] = (float)(k[p * Taps + t] / sum);
        }
        return k;
    }

    static double Bessel(double x)
    {
        double sum = 1, term = 1;
        for (int i = 1; i < 30; i++) { term *= x / (2 * i) * (x / (2 * i)); sum += term; }
        return sum;
    }

    public void Write(ReadOnlySpan<float> src)
    {
        int frames = src.Length / 2;
        long w = _write;
        for (int i = 0; i < frames; i++)
        {
            int at = (int)((w + i) & Mask) * 2;
            _data[at] = src[i * 2];
            _data[at + 1] = src[i * 2 + 1];
        }
        Volatile.Write(ref _write, w + frames);
    }

    /// <summary>Enche <paramref name="dst"/>. Devolve falso se só saiu silêncio.</summary>
    public bool Read(Span<float> dst)
    {
        int frames = dst.Length / 2;
        int target = Target;
        long w = Volatile.Read(ref _write);
        long avail = w - _read;

        if (target != _appliedTarget || avail > target + 9600)
        {
            _appliedTarget = target;
            _primed = false;
        }

        if (!_primed)
        {
            if (w < target || target < frames + Taps + 8)
            {
                if (target < frames + Taps + 8) _extra += 240;   // o dispositivo pede blocos maiores do que a folga
                dst.Clear();
                return false;
            }
            _read = w - target;
            avail = target;
            _frac = 0; _smooth = avail; _ratio = 1; _fade = 0;
            _primed = true;
        }

        // Controlo proporcional: acelera ou abranda no máximo 0,3 % para manter a folga.
        _smooth += (avail - _smooth) * 0.02;
        _ratio = 1 + Math.Clamp((_smooth - target) / 480.0 * 0.001, -0.003, 0.003);

        if (avail < (long)(frames * _ratio) + Taps + 2)
        {
            Underruns++;
            _primed = false;
            if (_extra < 2400) _extra += 240;  // cada falha aumenta a folga em 5 ms, até 50 ms
            dst.Clear();
            return false;
        }

        long r = _read;
        double frac = _frac;
        for (int i = 0; i < frames; i++)
        {
            double ph = frac * Phases;
            int p = (int)ph;
            float mix = (float)(ph - p), left = 0, right = 0;
            int k = p * Taps;
            for (int t = 0; t < Taps; t++)
            {
                float c = Kernel[k + t] + (Kernel[k + Taps + t] - Kernel[k + t]) * mix;
                int at = (int)((r + t) & Mask) * 2;
                left += _data[at] * c;
                right += _data[at + 1] * c;
            }
            if (_fade < FadeLength) { float f = (float)_fade++ / FadeLength; left *= f; right *= f; }
            dst[i * 2] = left;
            dst[i * 2 + 1] = right;
            frac += _ratio;
            int adv = (int)frac;
            r += adv;
            frac -= adv;
        }
        _frac = frac;
        _read = r;
        return true;
    }
}
