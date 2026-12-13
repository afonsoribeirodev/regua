using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using System.Windows.Threading;
using Regua.Model;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;

namespace Regua.Audio;

public enum PhoneState { Off, Connecting, On }
public sealed record PhoneInfo(string Id, string Name, PhoneState State);

/// <summary>
/// Faz do PC uma coluna Bluetooth para os telemóveis já emparelhados. O Windows recebe o som
/// e toca-o na saída predefinida, por isso entra na mesa como uma aplicação. Vive na tarefa da janela.
/// </summary>
public sealed class Phones : IDisposable
{
    /// <summary>O Windows só recebe som por Bluetooth desde a versão 2004.</summary>
    [SupportedOSPlatformGuard("windows10.0.19041.0")]
    public static bool Supported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    sealed class Phone
    {
        public required string Id, Name;
        public PhoneState State;
        public AudioPlaybackConnection? Link;
    }

    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly List<Phone> _all = new();
    DeviceWatcher? _watcher;
    bool _accept, _gone;

    public IReadOnlyList<PhoneInfo> List => _all.Select(p => new PhoneInfo(p.Id, p.Name, p.State)).ToList();
    public event Action? Changed;

    public Phones(bool accept)
    {
        _accept = accept;
        if (!Supported) return;
        try
        {
            _watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector());
            _watcher.Added += (_, d) => Ui(() => Found(d.Id, d.Name));
            _watcher.Updated += (_, _) => { };
            _watcher.Removed += (_, d) => Ui(() => Lost(d.Id));
            _watcher.Start();
        }
        catch (Exception e) { Log.Write("Telemóvel: " + e.Message); }
    }

    void Ui(Action a) => _ui.BeginInvoke(() => { if (!_gone) a(); });

    void Found(string id, string name)
    {
        if (_all.Any(p => p.Id == id)) return;
        var p = new Phone { Id = id, Name = name };
        _all.Add(p);
        Changed?.Invoke();
        if (_accept) _ = Listen(p);
    }

    void Lost(string id)
    {
        if (_all.FirstOrDefault(p => p.Id == id) is not { } p) return;
        Drop(p);
        _all.Remove(p);
        Changed?.Invoke();
    }

    /// <summary>Com isto ligado, basta escolher o PC no telemóvel; sem isto, só liga pela Régua.</summary>
    public void Accept(bool on)
    {
        _accept = on;
        foreach (var p in _all.Where(p => p.State == PhoneState.Off).ToList())
            if (on) _ = Listen(p); else Drop(p);
    }

    async Task<bool> Listen(Phone p)
    {
        if (!Supported) return false;
        if (p.Link != null) return true;
        try
        {
            var link = AudioPlaybackConnection.TryCreateFromId(p.Id);
            if (link == null) return false;
            p.Link = link;
            link.StateChanged += (c, _) => Ui(() => { if (p.Link == c) Moved(p); });
            await link.StartAsync();
            return p.Link == link;
        }
        catch (Exception e) { Log.Write("Telemóvel: " + e.Message); Drop(p); return false; }
    }

    void Moved(Phone p)
    {
        if (!Supported || p.Link == null) return;
        if (p.Link.State == AudioPlaybackConnectionState.Opened) { Set(p, PhoneState.On); return; }
        if (p.State != PhoneState.On) return;
        // Desligou-se do lado do telemóvel. Uma ligação fechada não volta a abrir: começa-se outra.
        Drop(p);
        if (_accept) _ = Listen(p);
    }

    /// <summary>Liga o telemóvel. Devolve o que dizer à pessoa se falhar, ou null se correu bem.</summary>
    public async Task<string?> Connect(string id)
    {
        if (!Supported || _all.FirstOrDefault(p => p.Id == id) is not { State: PhoneState.Off } p) return null;
        Set(p, PhoneState.Connecting);
        try
        {
            if (await Listen(p) && p.Link is { } link)
            {
                var r = await link.OpenAsync();
                if (r.Status == AudioPlaybackConnectionOpenResultStatus.Success) { if (p.Link == link) Set(p, PhoneState.On); return null; }
                Log.Write($"Telemóvel: {r.Status} {r.ExtendedError?.Message}");
            }
        }
        catch (Exception e) { Log.Write("Telemóvel: " + e.Message); }
        Drop(p);
        if (_accept) _ = Listen(p);
        return $"{p.Name} não respondeu. Vê se tem o Bluetooth ligado e está perto.";
    }

    public void Disconnect(string id)
    {
        if (_all.FirstOrDefault(p => p.Id == id) is not { } p) return;
        Drop(p);
        if (_accept) _ = Listen(p);
    }

    void Drop(Phone p)
    {
        var link = p.Link;
        p.Link = null;
        try { if (Supported) link?.Dispose(); } catch (Exception e) { Log.Write("Telemóvel: " + e.Message); }
        Set(p, PhoneState.Off);
    }

    void Set(Phone p, PhoneState s)
    {
        if (p.State == s) return;
        p.State = s;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _gone = true;
        Changed = null;
        try { if (Supported) _watcher?.Stop(); } catch (Exception e) { Log.Write("Telemóvel: " + e.Message); }
        foreach (var p in _all) Drop(p);
    }
}
