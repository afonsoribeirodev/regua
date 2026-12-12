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

    [Fact]
    public void Definicoes_antigas_passam_para_o_nome_novo()
    {
        var s = Regua.Model.Settings.Parse("""{"PriorityApps":["c:\\users\\x\\discord\\app-1.0.1\\discord.exe","vlc.exe"],"Ducked":{"c:\\a\\vlc.exe":0.5}}""");
        Assert.Equal(new[] { "discord.exe", "vlc.exe" }, s.PriorityApps);
        Assert.Equal(0.5f, s.Ducked["vlc.exe"]);
    }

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
