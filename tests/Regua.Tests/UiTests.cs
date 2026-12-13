using System;
using System.Threading;
using System.Windows.Input;
using Regua.Ui;
using Xunit;

public class UiTests
{
    [Fact]
    public void A_mesa_cabe_sempre_na_janela()
    {
        for (int apps = 0; apps <= 15; apps++)
            for (int outs = 0; outs <= 8; outs++)
                for (double w = StripLayout.Smallest(apps, outs); w < 2600; w += 13)
                {
                    var f = StripLayout.Fit(w, apps, outs);
                    Assert.True(f.Total(apps, outs) <= w + 0.01, $"{apps} aplicações, {outs} saídas, {w}");
                }
    }

    [Fact]
    public void A_roda_mexe_no_fader_sem_clicar() => OnSta(() =>
    {
        var f = new Fader { Value = 0.5 };
        double told = 0;
        f.Moved += (_, v) => told = v;
        Wheel(f, 120);
        Assert.Equal(0.52, f.Value, 3);
        Assert.Equal(0.52, told, 3);
        Wheel(f, -240);
        Assert.Equal(0.48, f.Value, 3);
        for (int i = 0; i < 4; i++) Wheel(f, 15);      // touchpad
        Assert.Equal(0.49, f.Value, 3);

        var k = new Knob();
        Wheel(k, 120);
        Assert.Equal(1, k.Value, 3);

        var l = new LineSlider { Value = 0.5 };        // nas Definições, a roda desce a página
        Wheel(l, 120);
        Assert.Equal(0.5, l.Value, 3);
    });

    [Theory]
    [InlineData("v1.3.0", "1.2.0", true, null, true)]
    [InlineData("v1.2.0", "1.2.0", true, null, false)]          // a mesma
    [InlineData("v1.10.0", "1.9.0", true, null, true)]          // 10 vem depois de 9
    [InlineData("v1.3.0", "1.2.0", false, null, false)]         // sem impressão digital
    [InlineData("v1.3.0", "1.2.0", true, "https://exemplo.test/", false)]
    public void So_aceita_versoes_novas_e_confirmaveis(string tag, string now, bool digest, string? site, bool ok)
    {
        string url = (site ?? "https://github.com/afonsoribeirodev/regua/releases/download/") + tag + "/Regua-Instalar.exe";
        string json = $$"""{"tag_name":"{{tag}}","assets":[{"name":"Regua-Instalar.exe","browser_download_url":"{{url}}","digest":{{(digest ? "\"sha256:" + new string('a', 64) + "\"" : "null")}}}]}""";
        Assert.Equal(ok, Regua.Model.Updater.Parse(json, Version.Parse(now)) != null);
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\SpotifyAB.SpotifyMusic_1.313.2972.0_x64__zpdnekdrzrea0\Spotify.exe", "spotifyab.spotifymusic")]
    [InlineData(@"C:\Users\x\AppData\Local\Discord\app-1.0.9200\Discord.exe", "discord.exe")]
    [InlineData(@"C:\Program Files (x86)\Steam\bin\cef\cef.win7x64\steamwebhelper.exe", "steam.exe")]
    public void A_aplicacao_reconhece_se_em_qualquer_versao(string path, string key) => Assert.Equal(key, Regua.Model.AppKey.Of(path));

    [Theory]
    [InlineData("Microfone (O meu telemóvel A2DP SNK)", "O meu telemóvel")]
    [InlineData("Microphone (Galaxy (S24) A2DP SNK)", "Galaxy (S24)")]
    [InlineData("Spotify", null)]
    [InlineData("", null)]
    public void Reconhece_o_som_do_telemovel(string session, string? name) => Assert.Equal(name, Regua.Audio.Hub.PhoneName(session));

    [Fact]
    public void Uma_saida_escondida_continua_escondida_com_outra_identidade()
    {
        var s = new Regua.Model.Settings();
        s.Output("a", "Monitor (NVIDIA)");
        s.HideOutput("Monitor (NVIDIA)", true);
        Assert.True(s.Output("b", "Monitor (NVIDIA)").Hidden);
        Assert.False(s.Output("c", "Colunas").Hidden);
        s.HideOutput("Monitor (NVIDIA)", false);
        Assert.DoesNotContain(s.Outputs, o => o.Hidden);
    }

    [Fact]
    public void Definicoes_antigas_passam_para_o_nome_novo()
    {
        var s = Regua.Model.Settings.Parse("""{"PriorityApps":["c:\\users\\x\\discord\\app-1.0.1\\discord.exe","vlc.exe"],"Ducked":{"c:\\a\\vlc.exe":0.5}}""");
        Assert.Equal(new[] { "discord.exe", "vlc.exe" }, s.PriorityApps);
        Assert.Equal(0.5f, s.Ducked["vlc.exe"]);
    }

    [Fact]
    public void Clicar_numa_banda_escolhe_a_sem_a_mudar() => OnSta(() =>
    {
        var c = Regua.Model.EqPresets.Flat();
        c.Bands[1].Gain = 1.5;
        double freq = c.Bands[1].Freq;
        var g = new EqGraph { Curve = c };
        g.Arrange(new System.Windows.Rect(0, 0, 900, 200));
        // Sítio da banda no gráfico, com as margens dele (30 à esquerda, 10 à direita, 8 em cima, 22 em baixo).
        double w = 860, h = 170;
        var dot = new System.Windows.Point(30 + w * Math.Log(freq / 20) / Math.Log(1000), 8 + h / 2 - 1.5 / 18 * h / 2);
        var off = dot + new System.Windows.Vector(6, 7);

        Assert.True(g.Press(off, 1));
        g.Drag(off);
        g.Drag(off + new System.Windows.Vector(1, 2));
        Assert.Equal(1, g.Selected);
        Assert.Equal((freq, 1.5), (c.Bands[1].Freq, c.Bands[1].Gain));

        // A arrastar, a banda acompanha o rato sem saltar para debaixo dele.
        g.Drag(off + new System.Windows.Vector(0, -h / 6));
        Assert.Equal(7.5, c.Bands[1].Gain, 1);
        Assert.Equal(freq, c.Bands[1].Freq, 0);
    });

    static void Wheel(Slide s, int delta) =>
        s.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.MouseWheelEvent });

    static void OnSta(Action a)
    {
        Exception? x = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { x = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (x != null) throw new Xunit.Sdk.XunitException(x.ToString());
    }
}
