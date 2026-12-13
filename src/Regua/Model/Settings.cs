using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Regua.Dsp;

namespace Regua.Model;

public sealed class EqBand
{
    public bool On { get; set; } = true;
    public FilterType Type { get; set; } = FilterType.Peak;
    public double Freq { get; set; } = 1000;
    public double Gain { get; set; }
    public double Q { get; set; } = 1;
    public EqBand Clone() => (EqBand)MemberwiseClone();
}

public sealed class EqCurve
{
    public double Preamp { get; set; }
    public List<EqBand> Bands { get; set; } = new();
    public EqCurve Clone() => new() { Preamp = Preamp, Bands = Bands.Select(b => b.Clone()).ToList() };
}

/// <summary>Par de curvas A/B, para comparar duas afinações do mesmo dispositivo.</summary>
public sealed class EqPair
{
    public bool On { get; set; } = true;
    public bool UseB { get; set; }
    public EqCurve A { get; set; } = EqPresets.Flat();
    public EqCurve B { get; set; } = EqPresets.Flat();

    [JsonIgnore]
    public EqCurve Active
    {
        get => UseB ? B : A;
        set { if (UseB) B = value; else A = value; }
    }
}

public sealed class OutputPrefs
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Alias { get; set; }
    [JsonIgnore] public string Label => Alias ?? Names.Output(Name);
    public bool Enabled { get; set; }
    public bool Hidden { get; set; }
    public bool Swap { get; set; }
    public bool Mono { get; set; }
    public double Balance { get; set; }
    public double DelayMs { get; set; }
    public EqPair Eq { get; set; } = new();
    public double Bass { get; set; }
    public double Mid { get; set; }
    public double Treble { get; set; }

    public void SetTone(string which, double v) { if (which == "0") Bass = v; else if (which == "1") Mid = v; else Treble = v; }

    /// <summary>O equalizador, se estiver ligado, mais os três potenciómetros, que contam sempre.</summary>
    public EqCurve? Sound()
    {
        if (!Eq.On && Bass == 0 && Mid == 0 && Treble == 0) return null;
        var c = Eq.On ? Eq.Active.Clone() : new EqCurve();
        if (Bass != 0) c.Bands.Add(new EqBand { Type = FilterType.LowShelf, Freq = 130, Gain = Bass, Q = 0.71 });
        if (Mid != 0) c.Bands.Add(new EqBand { Freq = 1200, Gain = Mid, Q = 0.6 });
        if (Treble != 0) c.Bands.Add(new EqBand { Type = FilterType.HighShelf, Freq = 5500, Gain = Treble, Q = 0.71 });
        c.Preamp -= Math.Max(0, Math.Max(Bass, Math.Max(Mid, Treble))) / 2;   // folga para não distorcer
        return c;
    }
}

public sealed class SceneOutput
{
    public string Id { get; set; } = "";
    public float Volume { get; set; }
}

public sealed class Scene
{
    public string Name { get; set; } = "";
    public List<SceneOutput> Outputs { get; set; } = new();
    public float General { get; set; } = 1;
}

public sealed class Settings
{
    /// <summary>A Régua trata do som sempre que possa; só a pessoa desliga isto.</summary>
    public bool MixerOn { get; set; } = true;
    public string? EntryId { get; set; }
    public string? PreviousDefaultId { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public bool Leveling { get; set; }
    public bool SeenTrayTip { get; set; }
    public int DuckPercent { get; set; } = 35;
    public List<string> PriorityApps { get; set; } = new();
    /// <summary>Aplicações sempre na mesa.</summary>
    public List<PinnedApp> Apps { get; set; } = new();
    /// <summary>Aplicações que a pessoa tirou da mesa, com o nome.</summary>
    public Dictionary<string, string> HiddenApps { get; set; } = new();
    /// <summary>O programa das luzes da MSI já foi escondido uma vez; se a pessoa o mostrar, fica.</summary>
    public bool LightsHidden { get; set; }
    /// <summary>As primeiras aplicações já foram postas na mesa.</summary>
    /// <summary>Deixar os telemóveis emparelhados ligarem-se ao PC quando quiserem.</summary>
    public bool PhoneAccept { get; set; }
    public bool AppsChosen { get; set; }

    /// <summary>Volumes originais das aplicações baixadas, para os repor se a app fechar a meio.</summary>
    public Dictionary<string, float> Ducked { get; set; } = new();

    public Dictionary<string, string> Hotkeys { get; set; } = new()
    {
        ["mic"] = "Ctrl+Shift+F9",
        ["next"] = "Ctrl+Shift+F10",
        ["mute"] = "Ctrl+Shift+F11",
    };
    public List<OutputPrefs> Outputs { get; set; } = new();
    public List<Scene> Scenes { get; set; } = new();

    public OutputPrefs Output(string id, string name)
    {
        var p = Outputs.FirstOrDefault(o => o.Id == id);
        if (p == null) Outputs.Add(p = new OutputPrefs { Id = id, Hidden = Outputs.Any(o => o.Name == name && o.Hidden) });
        p.Name = name;
        return p;
    }

    /// <summary>Copia equalizador e canais das saídas do Voicemeeter que também existem aqui.</summary>
    public void TakeFrom(IEnumerable<Regua.Audio.VoicemeeterBus> buses)
    {
        bool first = true;
        foreach (var b in buses)
        {
            var o = Outputs.FirstOrDefault(p => p.Name == b.DeviceName);
            if (o == null) continue;
            o.Swap = b.Swap; o.Mono = b.Mono;
            o.Eq.A = b.Curve; o.Eq.UseB = false; o.Eq.On = b.EqOn;
            if (b.Mute) continue;
            // Continua a ouvir-se onde se ouvia.
            if (first) { foreach (var x in Outputs) x.Enabled = false; first = false; }
            o.Enabled = true;
        }
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static string Folder => Environment.GetEnvironmentVariable("REGUA_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Regua");
    static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try { return Parse(File.ReadAllText(FilePath)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new Settings(); }
        catch (Exception e)
        {
            // Guarda uma cópia em vez de perder a configuração em silêncio.
            Log.Write("Definições ilegíveis: " + e.Message);
            try { File.Copy(FilePath, FilePath + ".estragado", true); } catch (IOException) { }
            return new Settings();
        }
    }

    public static Settings Parse(string json)
    {
        var s = JsonSerializer.Deserialize<Settings>(json, Json) ?? new Settings();
        // Até à 1.2 as aplicações eram guardadas pelo caminho completo.
        static string Key(string k) => k.Contains('\\') ? AppKey.Of(k) : k;
        s.PriorityApps = s.PriorityApps.Select(Key).Distinct().ToList();
        s.Ducked = s.Ducked.GroupBy(d => Key(d.Key)).ToDictionary(g => g.Key, g => g.First().Value);
        return s;
    }

    /// <summary>
    /// Esconde ou volta a mostrar uma saída. Vale para todas as que têm o mesmo nome, porque
    /// o Windows pode dar outra identidade ao mesmo aparelho quando ele se volta a ligar.
    /// </summary>
    public void HideOutput(string name, bool hide)
    {
        foreach (var o in Outputs.Where(o => o.Name == name)) { o.Hidden = hide; if (hide) o.Enabled = false; }
    }

    public void HideApp(string key, string name)
    {
        Apps.RemoveAll(a => a.Key == key);
        HiddenApps[key] = name;
    }

    public void Pin(string key, string name, string? icon)
    {
        HiddenApps.Remove(key);
        if (Apps.All(a => a.Key != key)) Apps.Add(new PinnedApp { Key = key, Name = name, Icon = icon });
    }
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static void SaveText(string json)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { Log.Write("Não foi possível guardar as definições: " + e.Message); }
    }
}

public static class Log
{
    static readonly object Gate = new();

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Settings.Folder);
                string path = Path.Combine(Settings.Folder, "regua.log");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
        }
        catch (Exception) { /* o registo nunca pode deitar a app abaixo */ }
    }
}
