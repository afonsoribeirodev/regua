using System;
using System.Linq;
using Regua.Dsp;
using Regua.Model;
using Xunit;

public class DspTests
{
    const double Rate = 48000;

    static float[] Sine(double f, int frames, float amp = 0.5f)
    {
        var b = new float[frames * 2];
        for (int i = 0; i < frames; i++) b[i * 2] = b[i * 2 + 1] = amp * (float)Math.Sin(2 * Math.PI * f * i / Rate);
        return b;
    }

    static double RmsDb(ReadOnlySpan<float> b)
    {
        double s = 0;
        foreach (var x in b) s += x * x;
        return 10 * Math.Log10(s / b.Length);
    }

    [Theory]
    [InlineData(FilterType.Peak, 1000, -12, 2, 1000)]
    [InlineData(FilterType.Peak, 158.7, -12.6, 9, 158.7)]
    [InlineData(FilterType.LowShelf, 100, 6, 0.71, 60)]
    [InlineData(FilterType.HighShelf, 8000, -5, 0.71, 12000)]
    [InlineData(FilterType.LowCut, 200, 0, 0.71, 100)]
    public void O_som_filtrado_corresponde_a_curva_desenhada(FilterType type, double f, double gain, double q, double test)
    {
        var curve = new EqCurve { Bands = { new EqBand { Type = type, Freq = f, Gain = gain, Q = q } } };
        var eq = new Equalizer(Rate);
        eq.Set(curve);
        var buf = Sine(test, 96000);
        double before = RmsDb(buf.AsSpan(96000));
        eq.Process(buf);
        Assert.Equal(Equalizer.ResponseDb(curve, test), RmsDb(buf.AsSpan(96000)) - before, 1);
    }

    [Fact]
    public void Equalizador_plano_nao_altera_o_som()
    {
        var eq = new Equalizer(Rate);
        eq.Set(null);
        var buf = Sine(440, 4800);
        var copy = buf.ToArray();
        eq.Process(buf);
        Assert.Equal(copy, buf);
    }

    [Fact]
    public void Mudar_o_equalizador_a_meio_nao_faz_estalidos()
    {
        var eq = new Equalizer(Rate);
        var buf = Sine(200, 48000);
        float MaxStep(ReadOnlySpan<float> b) { float m = 0; for (int i = 2; i < b.Length; i += 2) m = Math.Max(m, Math.Abs(b[i] - b[i - 2])); return m; }
        float normal = MaxStep(buf);
        eq.Process(buf.AsSpan(0, 48000));
        eq.Set(new EqCurve { Bands = { new EqBand { Freq = 200, Gain = -12 } } });
        eq.Process(buf.AsSpan(48000));
        Assert.True(MaxStep(buf) < normal * 1.5, $"{MaxStep(buf)} vs {normal}");
    }

    [Fact]
    public void Limitador_nunca_passa_do_teto()
    {
        var lim = new Limiter(Rate);
        var rnd = new Random(1);
        var buf = new float[96000];
        for (int i = 0; i < buf.Length; i++) buf[i] = (float)(rnd.NextDouble() * 2 - 1) * (i / 2 % 5000 < 300 ? 4f : 0.4f);
        lim.Process(buf);
        Assert.True(buf.Max(Math.Abs) <= Limiter.Ceiling + 1e-3, $"pico {buf.Max(Math.Abs)}");
    }

    [Fact]
    public void Limitador_deixa_passar_som_normal_intacto()
    {
        var lim = new Limiter(Rate);
        var src = Sine(440, 4800, 0.9f);
        var buf = src.ToArray();
        lim.Process(buf);
        for (int i = 95 * 2; i < buf.Length; i++) Assert.Equal(src[i - 95 * 2], buf[i], 5);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.0003)]
    [InlineData(0.9997)]
    public void Relogios_diferentes_nao_causam_falhas(double drift)
    {
        var ring = new StereoRing { Target = 1440 };
        double fed = 0, phase = 0;
        var outBuf = new float[960];
        double worst = 0;
        for (int block = 0; block < 6000; block++)   // um minuto
        {
            fed += 480 * drift;
            int n = (int)fed; fed -= n;
            var src = new float[n * 2];
            for (int i = 0; i < n; i++) { src[i * 2] = src[i * 2 + 1] = 0.5f * (float)Math.Sin(phase); phase += 2 * Math.PI * 1000 / Rate; }
            ring.Write(src);
            bool ok = ring.Read(outBuf);
            if (block <= 100) continue;
            Assert.True(ok, $"falhou no bloco {block}");
            worst = Math.Max(worst, Math.Abs(RmsDb(outBuf) - (-9.03)));
        }
        Assert.Equal(0, ring.Underruns);
        Assert.True(worst < 0.1, $"nível desviou {worst} dB");
        Assert.Equal(drift, ring.Ratio, 4);
    }

    [Fact]
    public void Nivelador_aproxima_sons_baixos_e_altos()
    {
        double Out(float amp)
        {
            var lev = new Leveler(Rate) { On = true };
            var b = Sine(500, 144000, amp);
            lev.Process(b);
            return RmsDb(b.AsSpan(192000));
        }
        Assert.True(Out(0.5f) - Out(0.02f) < 20);   // à entrada são 28 dB
    }
}

public class ModelTests
{
    [Fact]
    public void Importa_perfil_AutoEq()
    {
        var c = EqPresets.Import("Preamp: -6.1 dB\r\nFilter 1: ON LSC Fc 105 Hz Gain 5.5 dB Q 0.70\r\nFilter 2: ON PK Fc 2.5 kHz Gain -3.2 dB Q 1.41\r\nFilter 3: OFF PK Fc 100 Hz Gain 1 dB Q 1\r\n");
        Assert.NotNull(c);
        Assert.Equal(-6.1, c!.Preamp);
        Assert.Equal(2, c.Bands.Count);
        Assert.Equal(FilterType.LowShelf, c.Bands[0].Type);
        Assert.Equal(2500, c.Bands[1].Freq);
        Assert.Equal(1.41, c.Bands[1].Q);
    }

    [Fact]
    public void Texto_qualquer_nao_e_um_perfil() => Assert.Null(EqPresets.Import("olá\nFilter 1: ON XX Fc . Hz"));

    [Fact]
    public void Exportar_e_importar_da_o_mesmo()
    {
        foreach (var (_, make) in EqPresets.All)
        {
            var c = make();
            var r = EqPresets.Import(EqPresets.Export(c))!;
            for (double f = 30; f < 16000; f *= 1.5) Assert.Equal(Equalizer.ResponseDb(c, f), Equalizer.ResponseDb(r, f), 1);
        }
    }

    [Fact]
    public void Definicoes_sobrevivem_a_guardar()
    {
        var s = new Settings { Leveling = true };
        var o = s.Output("id1", "Fones");
        o.Swap = true; o.Eq.UseB = true; o.Eq.B.Bands.Clear(); o.Eq.B.Bands.Add(new EqBand { Freq = 321 });
        var r = Settings.Parse(s.ToJson());
        Assert.True(r.Outputs[0].Swap);
        Assert.Equal(321, Assert.Single(r.Outputs[0].Eq.Active.Bands).Freq);
        Assert.Equal(6, r.Outputs[0].Eq.A.Bands.Count);
    }

    [Theory]
    [InlineData("Altifalantes (High Definition Audio Device)", "Colunas")]
    [InlineData("Auscultadores (High Definition Audio Device)", "Fones de fio")]
    [InlineData("Auscultadores (WF-C510)", "WF-C510")]
    [InlineData("KA240Y (NVIDIA High Definition Audio)", "Monitor KA240Y")]
    [InlineData("Auricular (Nor-Tec streaming mic)", "Fones do microfone")]
    public void Nomes_do_dia_a_dia(string windows, string expected) => Assert.Equal(expected, Names.Output(windows));

    [Fact]
    public void Graves_medios_e_agudos_somam_se_a_curva()
    {
        var o = new OutputPrefs { Bass = 6 };
        Assert.Equal(3, Equalizer.ResponseDb(o.Sound()!, 30), 0);      // +6 dB com 3 dB de folga
        Assert.Equal(-3, Equalizer.ResponseDb(o.Sound()!, 5000), 0);
        o.Eq.On = false;                                               // os potenciómetros contam sempre
        Assert.Equal(3, Equalizer.ResponseDb(o.Sound()!, 30), 0);
        o.Bass = 0;
        Assert.Null(o.Sound());
    }

    [Fact]
    public void Trazer_do_Voicemeeter_mantem_a_saida_que_se_ouvia()
    {
        var s = new Settings();
        s.Output("1", "Fones").Enabled = true;
        s.Output("2", "Colunas");
        s.TakeFrom(new[]
        {
            new Regua.Audio.VoicemeeterBus("Fones", true, false, true, Mute: true, new EqCurve()),
            new Regua.Audio.VoicemeeterBus("Colunas", false, false, true, Mute: false, new EqCurve()),
            new Regua.Audio.VoicemeeterBus("Outra", false, false, true, Mute: false, new EqCurve()),
        });
        Assert.True(s.Outputs[0].Swap);
        Assert.False(s.Outputs[0].Enabled);
        Assert.True(s.Outputs[1].Enabled);
    }
}
