using System;

namespace Regua.Dsp;

/// <summary>Limitador com antecipação: o sinal nunca passa do teto, sem cortar a onda.</summary>
public sealed class Limiter
{
    const int Look = 96;                       // 2 ms a 48 kHz
    public const float Ceiling = 0.97f;
    readonly float[] _delay = new float[Look * 2];
    readonly float[] _need = new float[Look];
    readonly float[] _box = new float[Look];
    readonly float _release;
    int _pos;
    float _env = 1;
    double _sum = Look;

    public Limiter(double rate)
    {
        _release = (float)(1 - Math.Exp(-1 / (0.12 * rate)));
        Array.Fill(_need, 1);
        Array.Fill(_box, 1);
    }

    public void Process(Span<float> buf)
    {
        for (int i = 0; i < buf.Length; i += 2)
        {
            float l = float.IsFinite(buf[i]) ? buf[i] : 0;
            float r = float.IsFinite(buf[i + 1]) ? buf[i + 1] : 0;
            float peak = Math.Max(Math.Abs(l), Math.Abs(r));
            float need = peak > Ceiling ? Ceiling / peak : 1;
            _need[_pos] = need;

            float min = need;
            if (_env < 1)
                foreach (float n in _need) if (n < min) min = n;
            _env = Math.Min(min, _env + (1 - _env) * _release);
            if (_env > 0.99999f) _env = 1;
            _sum += _env - _box[_pos];
            _box[_pos] = _env;
            float g = Math.Min(1, (float)(_sum / Look));

            int next = _pos + 1 == Look ? 0 : _pos + 1;
            _delay[_pos * 2] = l;
            _delay[_pos * 2 + 1] = r;
            // Sai a amostra mais antiga da janela, já com o ganho médio aplicado.
            buf[i] = Math.Clamp(_delay[next * 2] * g, -1, 1);
            buf[i + 1] = Math.Clamp(_delay[next * 2 + 1] * g, -1, 1);
            _pos = next;
        }
    }
}

/// <summary>Compressor suave que aproxima os sons baixos dos altos.</summary>
public sealed class Leveler
{
    readonly double _rate, _threshold, _ratio, _makeup, _attack, _release;
    double _power, _gainDb, _mix, _g = 1;

    public Leveler(double rate, double thresholdDb = -30, double ratio = 2.5, double makeupDb = 7)
    {
        _rate = rate; _threshold = thresholdDb; _ratio = ratio; _makeup = makeupDb;
        _attack = 1 - Math.Exp(-8 / (0.015 * rate));
        _release = 1 - Math.Exp(-8 / (0.35 * rate));
    }

    public volatile bool On;

    /// <summary>Volume geral já aplicado ao sinal, para o limiar acompanhar o volume.</summary>
    public double OffsetDb;

    public void Process(Span<float> buf)
    {
        double target = On ? 1 : 0;
        if (target == 0 && _mix < 1e-4) { _mix = 0; _g = 1; return; }
        double fade = 1 - Math.Exp(-1 / (0.05 * _rate));
        for (int i = 0; i < buf.Length; i += 2)
        {
            double l = buf[i], r = buf[i + 1];
            _power += (Math.Max(l * l, r * r) - _power) * 0.002;
            _mix += (target - _mix) * fade;
            if ((i & 15) == 0)
            {
                double over = 10 * Math.Log10(_power + 1e-12) - _threshold - OffsetDb;
                double want = over > 0 ? -over * (1 - 1 / _ratio) : 0;
                _gainDb += (want - _gainDb) * (want < _gainDb ? _attack : _release);
                _g = Math.Pow(10, (_gainDb + _makeup) * _mix / 20);
            }
            buf[i] = (float)(l * _g);
            buf[i + 1] = (float)(r * _g);
        }
    }
}
