using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Regua.Model;

/// <summary>Aplicação que a pessoa quer sempre na mesa, mesmo fechada.</summary>
public sealed class PinnedApp
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    public float Volume { get; set; } = 1;
    public bool Mute { get; set; }
    public string? OutputId { get; set; }
    /// <summary>Mudou com a aplicação fechada; aplica-se assim que ela abrir.</summary>
    public bool SoundChanged { get; set; }
    public bool OutputChanged { get; set; }
}

public static class AppKey
{
    /// <summary>LEDKeeper2, das luzes da MSI: abre som mas nunca toca nada.</summary>
    public const string Lights = "ledkeeper2.exe";

    // Programas que tocam através de outro processo.
    static readonly Dictionary<string, string> Helpers = new()
    {
        ["steamwebhelper.exe"] = "steam.exe",
        ["epicwebhelper.exe"] = "epicgameslauncher.exe",
        ["upc.exe"] = "ubisoftconnect.exe",
        ["discordcanaryhelper.exe"] = "discordcanary.exe",
    };

    /// <summary>
    /// Nome que não muda quando a aplicação se atualiza: muitas mudam de pasta em cada versão.
    /// As da Microsoft Store ficam com o nome do pacote, as outras com o do ficheiro.
    /// </summary>
    public static string Of(string path)
    {
        var parts = path.Split('\\');
        int store = Array.FindIndex(parts, p => p.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase));
        if (store >= 0 && store + 1 < parts.Length && parts[store + 1].IndexOf('_') is > 0 and var cut) return parts[store + 1][..cut].ToLowerInvariant();
        string file = parts[^1].ToLowerInvariant();
        return Helpers.GetValueOrDefault(file, file);
    }

    /// <summary>As que costumam ter som, pela ordem em que interessam na primeira vez.</summary>
    static readonly string[] Common =
    {
        "spotifyab.spotifymusic", "spotify.exe", "discord.exe", "tidal.exe", "deezer.exe", "itunes.exe", "appleinc.applemusicwin",
        "brave.exe", "chrome.exe", "firefox.exe", "opera.exe", "vivaldi.exe", "steam.exe", "5319275a.whatsappdesktop", "vlc.exe",
        "msteams", "zoom.exe", "obs64.exe", "robloxplayerbeta.exe", "epicgameslauncher.exe", "msedge.exe",
    };
    const int First = 7;

    public static IEnumerable<string> Suggest(IReadOnlyCollection<string> installed) => Common.Where(installed.Contains).Take(First);
}
