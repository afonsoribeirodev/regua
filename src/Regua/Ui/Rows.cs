using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Regua.Audio;
using Regua.Model;

namespace Regua.Ui;

/// <summary>O que uma linha de saída e uma de aplicação têm em comum.</summary>
public abstract class Row : INotifyPropertyChanged
{
    string _name = "", _sub = "";
    double _volume, _level;
    bool _mute, _quiet;
    long _held;

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise(string n) => PropertyChanged?.Invoke(this, new(n));
    protected bool Set<T>(ref T f, T v, [CallerMemberName] string n = "")
    {
        if (EqualityComparer<T>.Default.Equals(f, v)) return false;
        f = v; Raise(n); return true;
    }

    public string Name
    {
        get => _name;
        protected set { if (Set(ref _name, value)) foreach (var n in new[] { nameof(VolumeName), nameof(HideName), nameof(MuteName), nameof(OpenName) }) Raise(n); }
    }
    public string Sub { get => _sub; protected set { if (Set(ref _sub, value)) Raise(nameof(HasSub)); } }
    public bool HasSub => _sub.Length > 0;
    public double Volume { get => _volume; protected set { if (Set(ref _volume, value)) Raise(nameof(Percent)); } }
    public string Percent => Math.Round(_volume * 100).ToString("0");
    public double Level { get => _level; set => Set(ref _level, value); }
    public bool Mute { get => _mute; protected set { if (Set(ref _mute, value)) { Raise(nameof(MuteIcon)); Raise(nameof(MuteTip)); Raise(nameof(MuteName)); } } }
    /// <summary>Sem som, por estar silenciado ou desligado.</summary>
    public bool Quiet { get => _quiet; protected set => Set(ref _quiet, value); }
    public string MuteIcon => _mute ? "sem-som" : "som";
    public string MuteTip => _mute ? "Voltar a ouvir" : "Silenciar";
    public string MuteName => $"{MuteTip} {Name}";
    public string HideName => $"Esconder {Name}";
    public string VolumeName => $"Volume de {Name}";
    public string OpenName => $"Ajustar {Name}";

    /// <summary>Enquanto a pessoa arrasta, o valor do Windows (um pouco atrasado) é ignorado.</summary>
    public void Hold(double v) { _held = Environment.TickCount64 + 500; Volume = v; }
    protected void SetVolume(double v, long now) { if (now > _held) Volume = v; }
}

public sealed class OutputRow : Row
{
    bool _on;
    string _icon = "coluna", _join = "";
    public string Id { get; }
    public OutputRow(string id) => Id = id;

    public bool On { get => _on; private set { if (Set(ref _on, value)) Raise(nameof(JoinIcon)); } }
    double _bass, _mid, _treble;
    bool _swap;
    public double Bass { get => _bass; private set => Set(ref _bass, value); }
    public double Mid { get => _mid; private set => Set(ref _mid, value); }
    public double Treble { get => _treble; private set => Set(ref _treble, value); }
    public bool Swap { get => _swap; private set { if (Set(ref _swap, value)) { Raise(nameof(SwapTip)); Raise(nameof(SwapName)); } } }
    public string BassName => $"Graves de {Name}";
    public string MidName => $"Médios de {Name}";
    public string TrebleName => $"Agudos de {Name}";
    public string SwapTip => _swap ? "Esquerda e direita trocadas. Clica para voltar ao normal." : "Trocar esquerda e direita";
    public string SwapName => $"{(_swap ? "Destrocar" : "Trocar")} esquerda e direita em {Name}";
    public void Tone(OutputPrefs p) { Bass = p.Bass; Mid = p.Mid; Treble = p.Treble; Swap = p.Swap; }

    string _pick = "Ouvir";
    public string PickText { get => _pick; private set => Set(ref _pick, value); }
    public string JoinIcon => On ? "menos" : "juntar";
    public string DeviceIcon { get => _icon; private set => Set(ref _icon, value); }
    /// <summary>"Juntar" toca também aqui; "Tirar" deixa de tocar aqui. Vazio quando não faz sentido.</summary>
    public string JoinText { get => _join; private set { if (Set(ref _join, value)) foreach (var n in new[] { nameof(CanJoin), nameof(JoinTip), nameof(JoinName) }) Raise(n); } }
    public bool CanJoin => _join.Length > 0;
    public string JoinTip => On ? "Deixar de ouvir aqui" : "Ouvir aqui e nas outras ao mesmo tempo";
    public string JoinName => $"{JoinText} {Name}";
    public string PickName => $"Ouvir em {Name}";

    public void Update(OutputInfo o, Snapshot s, long now)
    {
        DeviceIcon = o.Kind switch { DeviceKind.Headphones => "fones", DeviceKind.Display => "monitor", DeviceKind.Digital => "saida", _ => "coluna" };
        Name = o.Name; On = o.On; Mute = o.Mute; Quiet = o.Mute || !o.On;
        foreach (var n in new[] { nameof(PickName), nameof(BassName), nameof(MidName), nameof(TrebleName), nameof(SwapName) }) Raise(n);
        PickText = o.Problem != null ? "Sem som" : o.On ? "A tocar" : "Ouvir";
        SetVolume(o.Volume, now);
        Sub = o.Problem ?? (!o.On ? "Clica para ouvir aqui" : o.Mute ? "Sem som" : "A tocar aqui");
        JoinText = !s.MixerOn ? "" : !o.On ? "Juntar" : s.Outputs.Count(x => x.On) > 1 ? "Tirar" : "";
    }
}

public sealed class AppRow : Row
{
    static readonly Dictionary<string, ImageSource> Icons = new();
    public string Key { get; }
    public ImageSource Icon { get; }
    public string? Path { get; private set; }
    public string? OutputId { get; private set; }
    public bool Priority { get; private set; }
    public bool Pinned { get; private set; }
    public bool CanHide => !Key.StartsWith(Audio.Hub.PhonePrefix);
    bool _open = true;
    public bool Open { get => _open; private set { if (Set(ref _open, value)) Raise(nameof(Tip)); } }
    public string Tip => _open ? Name : $"{Name} não está a usar som. O que mudares aqui fica guardado para quando abrir.";
    string _route = "Igual ao resto";
    public string Route { get => _route; private set { if (Set(ref _route, value)) Raise(nameof(RouteName)); } }
    public string RouteName => $"Onde se ouve {Name}: {Route}";

    public AppRow(AppInfo a)
    {
        Key = a.Key;
        if (!Icons.TryGetValue(Key, out var icon)) Icons[Key] = icon = LoadIcon(a.Path);
        Icon = icon;
    }

    public void Update(AppInfo a, Snapshot s, long now)
    {
        Path = a.Path;
        Name = a.Name; Mute = a.Mute; Open = a.Open; Pinned = a.Pinned; Quiet = a.Mute || !a.Open; OutputId = a.OutputId; Priority = a.Priority;
        SetVolume(a.Volume, now);
        string? to = a.OutputId == null || a.OutputId == s.EntryId ? null : s.Outputs.FirstOrDefault(o => o.Id == a.OutputId)?.Name;
        Route = to != null ? "Só em " + to : "Igual ao resto";
    }

    internal static ImageSource LoadIcon(string? path) => path?.StartsWith("svg:") == true ? SvgIcon.Image(path[4..], "Ink") : (path == null ? null : AppIcon.Load(path)) ?? SvgIcon.Image("windows", "Soft");
}
