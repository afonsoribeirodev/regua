using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Regua.Dsp;
using Regua.Model;

namespace Regua.Audio;

public enum DeviceKind { Speakers, Headphones, Digital, Display, Microphone }

public sealed record OutputInfo(string Id, string Name, DeviceKind Kind, bool On, float Volume, bool Mute, string? Problem);
public sealed record MicInfo(string Id, string Name);
public sealed record AppInfo(string Key, string Name, string? Path, float Volume, bool Mute, string? OutputId, bool Priority, bool Playing, bool Open = true, bool Pinned = false);

/// <summary>Fotografia do estado do som, refeita várias vezes por segundo para a janela mostrar.</summary>
public sealed record Snapshot(
    bool MixerOn, string? Problem, float General, bool GeneralMute, string? EntryId,
    IReadOnlyList<OutputInfo> Outputs, IReadOnlyList<OutputInfo> Entries,
    IReadOnlyList<MicInfo> Mics, string? MicId, float MicVolume, bool MicMute,
    IReadOnlyList<AppInfo> Apps, IReadOnlyList<Scene> Scenes, bool VoicemeeterBlocks);

/// <summary>
/// Dono de tudo o que toca no áudio do Windows. Corre numa só tarefa própria:
/// a janela pede alterações com Post e lê o resultado em Current.
/// </summary>
public sealed class Hub : IDisposable
{
    public const string GeneralKey = "geral", MicKey = "mic", AppPrefix = "app:", PhonePrefix = "telemovel:";

    /// <summary>O Windows chama "Microfone (Nome A2DP SNK)" ao som que chega de um telemóvel.</summary>
    public static string? PhoneName(string? session) =>
        session != null && session.EndsWith(" A2DP SNK)") && session.IndexOf('(') is >= 0 and var i ? session[(i + 1)..^" A2DP SNK)".Length] : null;

    sealed class Dev
    {
        public required MMDevice Device;
        public required string Id, Name;
        public DeviceKind Kind;
        public bool Virtual;
        public float Volume;
        public bool Mute;
    }

    sealed class Sess
    {
        public required AudioSessionControl Control;
        public required string Key;
        public uint Pid;
    }

    readonly Settings _s;
    readonly Thread _thread;
    readonly BlockingCollection<Action> _queue = new();
    readonly ConcurrentDictionary<string, float> _levels = new();
    readonly Dictionary<string, (string Name, string? Path)> _appNames = new();
    readonly Dictionary<string, string?> _routes = new();
    List<Dev> _outs = new(), _mics = new();
    List<Sess> _sessions = new();
    List<AppInfo> _apps = new();
    MMDeviceEnumerator _en = null!;
    Watcher _watcher = null!;
    Mixer? _mixer;
    string? _defaultOut, _defaultMic, _fallback, _problem;
    volatile bool _devicesDirty = true, _quit;
    bool _voicemeeter;
    bool _sessionsDirty, _hadOutput;
    long _saveAt, _voiceUntil;
    float _duck = 1;

    public volatile bool Visible = true;
    public Snapshot? Current { get; private set; }
    public float Level(string key) => _levels.GetValueOrDefault(key);

    public Hub(Settings settings)
    {
        _s = settings;
        _thread = new Thread(Run) { IsBackground = true, Name = "Áudio" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    sealed class Watcher : IMMNotificationClient
    {
        readonly Hub _hub;
        public Watcher(Hub hub) => _hub = hub;
        public void OnDeviceStateChanged(string id, DeviceState s) => _hub._devicesDirty = true;
        public void OnDeviceAdded(string id) => _hub._devicesDirty = true;
        public void OnDeviceRemoved(string id) => _hub._devicesDirty = true;
        public void OnDefaultDeviceChanged(DataFlow f, Role r, string id) { }
        public void OnPropertyValueChanged(string id, PropertyKey key) { }
    }

    // ---------------------------------------------------------------- pedidos da janela

    public void Post(Action a) { if (!_quit) _queue.Add(a); }

    /// <summary>Altera as definições e aplica-as. Pode ser chamado de qualquer lado.</summary>
    public void Edit(Action<Settings> change)
    {
        lock (_s) change(_s);
        Touch();
        Post(SyncMixer);
    }

    public T Read<T>(Func<Settings, T> read) { lock (_s) return read(_s); }
    void Touch() => Interlocked.CompareExchange(ref _saveAt, Environment.TickCount64 + 800, 0);

    void SaveNow()
    {
        Interlocked.Exchange(ref _saveAt, 0);
        string json;
        lock (_s) json = _s.ToJson();
        Settings.SaveText(json);
    }

    public void SetMixer(bool on) => Post(() =>
    {
        lock (_s) _s.MixerOn = on;
        Touch();
        if (on) TakeSound(); else StopMixer(true);
    });

    public void SetGeneral(float v) => Post(() => WithDefault(d => d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0, 1)));
    public void ToggleGeneralMute() => Post(() => WithDefault(d =>
    {
        bool m = d.AudioEndpointVolume.Mute = !d.AudioEndpointVolume.Mute;
        if (_mixer != null) _mixer.Muted = m;
    }));

    public void SetOutputVolume(string id, float v) => Post(() => With(_outs, id, d => d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0, 1)));
    public void SetOutputMute(string id, bool m) => Post(() => With(_outs, id, d => d.AudioEndpointVolume.Mute = m));

    public void ToggleOutput(string id) => Post(() =>
    {
        if (_mixer == null) { MakeDefault(id); return; }
        lock (_s) { var p = Prefs(id); if (p != null) p.Enabled = !p.Enabled; }
        _fallback = null;
        Touch(); SyncMixer();
    });

    public void Solo(string id) => Post(() => SoloNow(id));

    /// <summary>Passa para a saída seguinte e diz qual ficou.</summary>
    public void NextOutput(Action<string> done) => Post(() =>
    {
        var list = VisibleOutputs();
        if (list.Count == 0) return;
        int at = list.FindIndex(d => IsOn(d.Id));
        var next = list[(at + 1) % list.Count];
        SoloNow(next.Id);
        done(Label(next));
    });

    public void SelectMic(string id) => Post(() => { Policy.SetDefault(id, true); _defaultMic = id; });
    public void SetMicVolume(float v) => Post(() => With(_mics, _defaultMic, d => d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0, 1)));
    public void ToggleMicMute(Action<bool>? done = null) => Post(() => With(_mics, _defaultMic, d =>
    {
        bool m = d.AudioEndpointVolume.Mute = !d.AudioEndpointVolume.Mute;
        done?.Invoke(m);
    }));

    public void SetAppVolume(string key, float v) => Post(() =>
    {
        v = Math.Clamp(v, 0, 1);
        bool ducked;
        lock (_s) { ducked = _s.Ducked.ContainsKey(key); if (ducked) _s.Ducked[key] = v; }
        foreach (var s in _sessions.Where(x => x.Key == key)) Try(() => s.Control.SimpleAudioVolume.Volume = ducked ? v * _duck : v);
        Keep(key, p => p.Volume = v, p => p.SoundChanged = true);
        PatchApp(key, a => a with { Volume = v });
    });

    public void SetAppMute(string key, bool m) => Post(() =>
    {
        foreach (var s in _sessions.Where(x => x.Key == key)) Try(() => s.Control.SimpleAudioVolume.Mute = m);
        Keep(key, p => p.Mute = m, p => p.SoundChanged = true);
        PatchApp(key, a => a with { Mute = m });
    });

    public void SetAppOutput(string key, string? deviceId) => Post(() =>
    {
        foreach (uint pid in _sessions.Where(x => x.Key == key).Select(x => x.Pid).Distinct()) Policy.SetAppOutput(pid, deviceId);
        _routes[key] = deviceId;
        Keep(key, p => p.OutputId = deviceId, p => p.OutputChanged = true);
        PatchApp(key, a => a with { OutputId = deviceId });
        _sessionsDirty = true;
    });

    public void SetAppPriority(string key, bool on) => Post(() =>
    {
        lock (_s) { _s.PriorityApps.Remove(key); if (on) _s.PriorityApps.Add(key); }
        PatchApp(key, a => a with { Priority = on });
        Touch();
    });

    /// <summary>Guarda na aplicação fixa e, se ela estiver fechada, deixa a mudança à espera de que abra.</summary>
    void Keep(string key, Action<PinnedApp> set, Action<PinnedApp> later)
    {
        lock (_s)
        {
            if (_s.Apps.FirstOrDefault(a => a.Key == key) is not { } p) return;
            set(p);
            if (_sessions.All(s => s.Key != key)) later(p);
        }
        Touch();
    }

    volatile HashSet<string> _phonesOn = new();
    /// <summary>Telemóveis ligados agora, pelo nome.</summary>
    public void SetPhones(IEnumerable<string> names) { _phonesOn = names.ToHashSet(); Post(() => _sessionsDirty = true); }

    /// <summary>Muda que aplicações estão na mesa.</summary>
    public void EditApps(Action<Settings> change)
    {
        lock (_s) change(_s);
        Touch();
        Post(() => _sessionsDirty = true);
    }

    void PatchApp(string key, Func<AppInfo, AppInfo> f)
    {
        int i = _apps.FindIndex(a => a.Key == key);
        if (i >= 0) _apps[i] = f(_apps[i]);
    }

    public void SaveScene(string name) => Post(() =>
    {
        var scene = new Scene { Name = name, General = General().Volume };
        foreach (var d in VisibleOutputs().Where(d => IsOn(d.Id))) scene.Outputs.Add(new SceneOutput { Id = d.Id, Volume = d.Volume });
        lock (_s)
        {
            int i = _s.Scenes.FindIndex(x => x.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
            if (i >= 0) _s.Scenes[i] = scene; else _s.Scenes.Add(scene);
        }
        Touch();
    });

    public void DeleteScene(string name) => Edit(s => s.Scenes.RemoveAll(x => x.Name == name));

    public void ApplyScene(Scene scene) => Post(() =>
    {
        var there = scene.Outputs.Where(o => _outs.Any(d => d.Id == o.Id)).ToList();
        if (there.Count == 0) return;
        foreach (var o in there) With(_outs, o.Id, d => d.AudioEndpointVolume.MasterVolumeLevelScalar = o.Volume);
        if (_mixer == null) { MakeDefault(there[0].Id); return; }
        lock (_s) foreach (var p in _s.Outputs) p.Enabled = there.Any(o => o.Id == p.Id);
        _fallback = null;
        WithDefault(d => d.AudioEndpointVolume.MasterVolumeLevelScalar = scene.General);
        Touch(); SyncMixer();
    });

    /// <summary>Espectro da saída, para desenhar por trás do equalizador.</summary>
    public Spectrum? SpectrumOf(string id) => _laneView.GetValueOrDefault(id)?.Spectrum;
    volatile Dictionary<string, Lane> _laneView = new();

    // ---------------------------------------------------------------- ciclo principal

    void Run()
    {
        _en = new MMDeviceEnumerator();
        _watcher = new Watcher(this);
        _en.RegisterEndpointNotificationCallback(_watcher);
        Guard(Begin);

        long next = 0, sessionsAt = 0, takeAt = 0;
        while (!_quit)
        {
            if (_queue.TryTake(out var job, 30)) { Guard(job); while (_queue.TryTake(out job)) Guard(job); }
            if (_quit) break;
            Guard(Meters);
            Guard(Duck);
            long now = Environment.TickCount64;
            if (now < next) continue;
            next = now + 90;
            if (_devicesDirty) { Guard(RefreshDevices); Guard(SyncMixer); sessionsAt = 0; }
            Guard(ReadVolumes);
            Guard(WatchDefault);
            if (now >= takeAt) { takeAt = now + 1500; Guard(TakeSound); }
            bool needApps; lock (_s) needApps = Visible || _s.PriorityApps.Count > 0 || _s.Apps.Any(a => a.SoundChanged || a.OutputChanged);
            if (needApps && (now >= sessionsAt || _sessionsDirty)) { Guard(RefreshSessions); sessionsAt = now + 1200; }
            Guard(Publish);
            long save = Interlocked.Read(ref _saveAt);
            if (save != 0 && now > save) SaveNow();
        }
        Guard(Finish);
    }

    static void Guard(Action a)
    {
        try { a(); }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or InvalidOperationException or NullReferenceException)
        {
            // Um dispositivo pode desaparecer a meio de qualquer chamada; a volta seguinte refaz a lista.
            Log.Write($"{e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
        }
    }

    static void Try(Action a) { try { a(); } catch (COMException) { } }

    void Begin()
    {
        RefreshDevices();
        RefreshSessions();
        _defaultOut = DefaultId(DataFlow.Render);
        // Se a app foi morta a meio, repor o que tinha ficado alterado.
        lock (_s)
        {
            foreach (var (key, vol) in _s.Ducked)
                foreach (var s in _sessions.Where(x => x.Key == key)) Try(() => s.Control.SimpleAudioVolume.Volume = vol);
            _s.Ducked.Clear();
        }
        if (_defaultOut != null && _defaultOut == _s.EntryId && _s.PreviousDefaultId != null) RestoreDefault();
        TakeSound();
    }

    void Finish()
    {
        EndDuck();
        StopMixer(true);
        SaveNow();
        _en.UnregisterEndpointNotificationCallback(_watcher);
    }

    public void Dispose()
    {
        if (_quit) return;
        _quit = true;
        _queue.Add(() => { });
        _thread.Join(5000);
    }

    // ---------------------------------------------------------------- dispositivos

    static readonly PropertyKey FormFactor = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);
    static readonly string[] VirtualNames = { "VB-Audio", "Voicemeeter", "CABLE", "NVIDIA Virtual", "NVIDIA Broadcast", "Steam Streaming", "Nahimic", "Virtual Audio" };

    void RefreshDevices()
    {
        _devicesDirty = false;
        _outs = Scan(DataFlow.Render, _outs);
        _mics = Scan(DataFlow.Capture, _mics);
        lock (_s)
        {
            foreach (var d in _outs.Where(d => !d.Virtual)) _s.Output(d.Id, d.Name);
            if (_s.EntryId == null || _outs.All(d => d.Id != _s.EntryId))
            {
                var pick = _outs.FirstOrDefault(d => d.Kind == DeviceKind.Digital && !d.Virtual)
                    ?? _outs.FirstOrDefault(d => d.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase));
                if (pick != null) _s.EntryId = pick.Id;
            }
        }
    }

    List<Dev> Scan(DataFlow flow, List<Dev> old)
    {
        var list = new List<Dev>();
        foreach (var d in _en.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            try
            {
                var keep = old.FirstOrDefault(o => o.Id == d.ID);
                if (keep != null) { list.Add(keep); d.Dispose(); continue; }
                string name = d.FriendlyName;
                int form = d.Properties.Contains(FormFactor) ? Convert.ToInt32(d.Properties[FormFactor].Value) : 1;
                list.Add(new Dev
                {
                    Device = d, Id = d.ID, Name = name,
                    Virtual = VirtualNames.Any(v => name.Contains(v, StringComparison.OrdinalIgnoreCase)),
                    Kind = flow == DataFlow.Capture ? DeviceKind.Microphone : form switch
                    {
                        3 or 5 or 6 => DeviceKind.Headphones, 8 => DeviceKind.Digital, 9 => DeviceKind.Display, _ => DeviceKind.Speakers,
                    },
                });
            }
            catch (COMException) { _devicesDirty = true; }
        }
        foreach (var o in old.Except(list)) o.Device.Dispose();
        return list.OrderBy(d => d.Kind switch { DeviceKind.Headphones => 0, DeviceKind.Speakers => 1, _ => 2 }).ThenBy(d => d.Name).ToList();
    }

    OutputPrefs? Prefs(string id) => _s.Outputs.FirstOrDefault(o => o.Id == id);
    string Label(Dev d) { lock (_s) return Prefs(d.Id)?.Label ?? Names.Output(d.Name); }

    List<Dev> VisibleOutputs()
    {
        lock (_s) return _outs.Where(d => !d.Virtual && d.Id != _s.EntryId && Prefs(d.Id)?.Hidden != true).ToList();
    }

    bool IsOn(string id)
    {
        if (_mixer == null) return id == _defaultOut;
        lock (_s) return Prefs(id)?.Enabled == true;
    }

    string? DefaultId(DataFlow flow)
    {
        if (!_en.HasDefaultAudioEndpoint(flow, Role.Multimedia)) return null;
        using var d = _en.GetDefaultAudioEndpoint(flow, Role.Multimedia);
        return d.ID;
    }

    void MakeDefault(string id) { Policy.SetDefault(id, false); _defaultOut = id; }

    static void With(List<Dev> list, string? id, Action<MMDevice> a)
    {
        if (list.FirstOrDefault(x => x.Id == id) is { } d) { a(d.Device); ReadVolume(d); }
    }
    void WithDefault(Action<MMDevice> a) => With(_outs, _defaultOut, a);

    static void ReadVolume(Dev d)
    {
        d.Volume = d.Device.AudioEndpointVolume.MasterVolumeLevelScalar;
        d.Mute = d.Device.AudioEndpointVolume.Mute;
    }

    void ReadVolumes()
    {
        foreach (var d in _outs) if (!d.Virtual || d.Id == _defaultOut) Try(() => ReadVolume(d));
        foreach (var d in _mics) if (d.Id == _defaultMic) Try(() => ReadVolume(d));
        if (_mixer == null || _outs.FirstOrDefault(d => d.Id == _s.EntryId) is not { } entry) return;
        var v = entry.Device.AudioEndpointVolume;
        bool hardware = (v.HardwareSupport & EEndpointHardwareSupport.Volume) != 0;
        _mixer.Muted = entry.Mute;
        _mixer.Gain = hardware ? (float)Math.Pow(10, v.MasterVolumeLevel / 20) : 1;
        _mixer.VolumeDb = hardware ? 0 : v.MasterVolumeLevel;
    }

    (float Volume, bool Mute) General() => _outs.FirstOrDefault(d => d.Id == _defaultOut) is { } d ? (d.Volume, d.Mute) : (0, false);

    // ---------------------------------------------------------------- misturador

    /// <summary>Assume o som assim que for possível, sem a pessoa ter de ligar nada.</summary>
    void TakeSound()
    {
        _voicemeeter = Voicemeeter.Running();
        bool want; lock (_s) want = _s.MixerOn;
        // O Voicemeeter prende as saídas; começar agora deixaria o PC sem som.
        if (!want || _mixer != null || _voicemeeter) return;
        StartMixer();
        if (_mixer != null) ReviveMic();
    }

    /// <summary>Um microfone do Voicemeeter com ele fechado só dá silêncio: passa para um verdadeiro.</summary>
    void ReviveMic()
    {
        var mic = _mics.FirstOrDefault(m => m.Id == DefaultId(DataFlow.Capture));
        if (mic is not { Virtual: true } || !mic.Name.Contains("Voicemeeter")) return;
        var real = _mics.Where(m => !m.Virtual).OrderBy(m => Names.Short(m.Name) == "Microfone").FirstOrDefault();
        if (real != null) { Policy.SetDefault(real.Id, true); _defaultMic = real.Id; }
    }

    void StartMixer()
    {
        if (_mixer != null) return;
        string? entry; lock (_s) entry = _s.EntryId;
        if (entry == null || _outs.All(d => d.Id != entry))
        {
            _problem = "Falta uma saída livre para a Régua tratar do som. Vê como resolver nas Definições.";
            return;
        }
        _problem = null;
        string? before = DefaultId(DataFlow.Render);
        lock (_s)
        {
            if (before != null && before != entry) _s.PreviousDefaultId = before;
            var there = _outs.Where(d => !d.Virtual && d.Id != entry).ToList();
            if (!there.Any(d => Prefs(d.Id)!.Enabled))
            {
                var first = there.FirstOrDefault(d => d.Id == before && Prefs(d.Id)?.Hidden != true) ?? there.FirstOrDefault(d => Prefs(d.Id)?.Hidden != true);
                if (first != null) Prefs(first.Id)!.Enabled = true;
            }
        }
        SaveNow();   // antes de mexer no Windows, para poder repor se algo falhar
        _mixer = new Mixer(entry);
        SyncMixer();
        MakeDefault(entry);
        ReadVolumes();
    }

    void StopMixer(bool restore)
    {
        if (_mixer == null) return;
        if (restore) Guard(RestoreDefault);
        _laneView = new();
        _mixer.Dispose();
        _mixer = null;
        Touch();
    }

    void RestoreDefault()
    {
        string? prev; lock (_s) prev = _s.PreviousDefaultId;
        var d = _outs.FirstOrDefault(x => x.Id == prev);
        // Um dispositivo do Voicemeeter com o Voicemeeter fechado deixaria o PC sem som.
        if (d == null || (d.Virtual && d.Name.Contains("Voicemeeter") && !Voicemeeter.Running()))
            lock (_s) d = VisibleOutputs().FirstOrDefault(x => Prefs(x.Id)!.Enabled) ?? VisibleOutputs().FirstOrDefault();
        if (d != null) MakeDefault(d.Id);
    }

    void SyncMixer()
    {
        if (_mixer == null) return;
        var wanted = new List<OutputPrefs>();
        lock (_s)
        {
            if (_outs.All(d => d.Id != _s.EntryId)) { _problem = "A saída emprestada desapareceu."; goto lost; }
            var there = _outs.Where(d => !d.Virtual && d.Id != _s.EntryId).Select(d => Prefs(d.Id)!).ToList();
            var on = there.Where(p => p.Enabled).ToList();
            if (_fallback != null && on.Any(p => p.Id != _fallback))
            {
                // O dispositivo que tinha sido desligado voltou: larga o substituto.
                on.RemoveAll(p => p.Id == _fallback);
                if (Prefs(_fallback) is { } f) f.Enabled = false;
                _fallback = null;
            }
            if (on.Count == 0 && _hadOutput && _s.Outputs.Any(p => p.Enabled && there.All(t => t.Id != p.Id)))
            {
                // Os Bluetooth desligaram-se: o som passa para outra saída em vez de desaparecer.
                var f = there.FirstOrDefault(p => !p.Hidden);
                if (f != null) { f.Enabled = true; _fallback = f.Id; on.Add(f); }
            }
            _hadOutput = on.Count > 0;
            wanted.AddRange(on);
            _mixer.Leveling = _s.Leveling;
            _mixer.SetOutputs(wanted);
            var view = new Dictionary<string, Lane>();
            foreach (var p in wanted)
                if (_mixer.Find(p.Id) is { } lane) { lane.Apply(p); view[p.Id] = lane; }
            _laneView = view;
            return;
        }
    lost:
        StopMixer(true);
    }

    void SoloNow(string id)
    {
        if (_mixer == null) { MakeDefault(id); return; }
        lock (_s) foreach (var p in _s.Outputs) p.Enabled = p.Id == id;
        _fallback = null;
        Touch(); SyncMixer();
    }

    /// <summary>
    /// O Windows muda o predefinido sozinho quando se ligam fones, e a pessoa pode
    /// mudá-lo no painel de som. Nos dois casos respeita-se a escolha sem sair do misturador.
    /// </summary>
    void WatchDefault()
    {
        string? now = DefaultId(DataFlow.Render);
        _defaultMic = DefaultId(DataFlow.Capture);
        if (_mixer == null || now == null || now == _s.EntryId) { _defaultOut = now; return; }
        var d = _outs.FirstOrDefault(x => x.Id == now);
        if (d == null) { _devicesDirty = true; return; }
        if (d.Virtual)
        {
            // Alguém escolheu de propósito um dispositivo virtual: não lutar com isso.
            _defaultOut = now;
            StopMixer(false);
            lock (_s) _s.MixerOn = false;
            return;
        }
        bool ignore; lock (_s) ignore = Prefs(now)?.Hidden == true;
        if (!ignore) SoloNow(now);
        MakeDefault(_s.EntryId!);
    }

    // ---------------------------------------------------------------- aplicações

    void RefreshSessions()
    {
        _sessionsDirty = false;
        var list = new List<Sess>();
        var apps = new Dictionary<string, AppInfo>();
        foreach (var d in _outs.ToList())
            Try(() =>
            {
                var mgr = d.Device.AudioSessionManager;
                mgr.RefreshSessions();
                var all = mgr.Sessions;
                for (int i = 0; i < (all?.Count ?? 0); i++)
                {
                    var c = all![i];
                    try { if (!AddSession(c, list, apps)) c.Dispose(); }
                    catch (COMException) { c.Dispose(); }
                }
            });
        foreach (var s in _sessions) s.Control.Dispose();
        _sessions = list;
        lock (_s)
        {
            foreach (var p in _s.Apps) apps[p.Key] = Pinned(p, apps.GetValueOrDefault(p.Key));
            if (!_s.LightsHidden && apps.TryGetValue(AppKey.Lights, out var lights))
            {
                _s.LightsHidden = true;
                if (!lights.Pinned) _s.HideApp(lights.Key, lights.Name);
                Touch();
            }
            foreach (var key in _s.HiddenApps.Keys) apps.Remove(key);
        }
        _apps = apps.Values.OrderBy(a => a.Key == "sistema").ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var k in _levels.Keys.Where(k => k.StartsWith(AppPrefix) && !apps.ContainsKey(k[AppPrefix.Length..])).ToList()) _levels.TryRemove(k, out _);
    }

    /// <summary>Junta o que está guardado de uma aplicação fixa ao que ela tem agora, se estiver aberta.</summary>
    AppInfo Pinned(PinnedApp p, AppInfo? now)
    {
        bool first = _s.PriorityApps.Contains(p.Key);
        if (now == null) return new AppInfo(p.Key, p.Name, p.Icon, p.Volume, p.Mute, p.OutputId, first, false, Open: false, Pinned: true);
        var mine = _sessions.Where(s => s.Key == p.Key).ToList();
        if (p.SoundChanged)
        {
            if (_s.Ducked.ContainsKey(p.Key)) _s.Ducked[p.Key] = p.Volume;
            float v = _s.Ducked.ContainsKey(p.Key) ? p.Volume * _duck : p.Volume;
            foreach (var s in mine) Try(() => { s.Control.SimpleAudioVolume.Volume = v; s.Control.SimpleAudioVolume.Mute = p.Mute; });
            now = now with { Volume = p.Volume, Mute = p.Mute };
            p.SoundChanged = false;
        }
        if (p.OutputChanged)
        {
            p.OutputChanged = false;
            foreach (uint pid in mine.Select(s => s.Pid).Distinct()) Try(() => Policy.SetAppOutput(pid, p.OutputId));
            _routes[p.Key] = p.OutputId;
            now = now with { OutputId = p.OutputId };
        }
        (p.Volume, p.Mute, p.OutputId) = (now.Volume, now.Mute, now.OutputId);
        return now with { Name = p.Name, Path = p.Icon ?? now.Path, Pinned = true };
    }

    bool AddSession(AudioSessionControl c, List<Sess> list, Dictionary<string, AppInfo> apps)
    {
        if (c.State == AudioSessionState.AudioSessionStateExpired) return false;
        uint pid = c.GetProcessID;
        if (pid == Environment.ProcessId) return false;
        string key; string name; string? path = null;
        if (pid == 0 || c.IsSystemSoundsSession) { key = "sistema"; name = "Windows"; }
        else if (PhoneName(c.DisplayName) is { } phone)
        {
            // O Windows guarda a sessão depois de o telemóvel se desligar.
            if (!_phonesOn.Contains(phone) && c.State != AudioSessionState.AudioSessionStateActive) return false;
            key = PhonePrefix + phone; name = phone; path = "svg:telemovel";
            _routes[key] = null;   // toca sempre onde tocam as outras
        }
        else
        {
            path = Native.AppPath(pid);
            if (path == null) return false;
            if (System.IO.Path.GetFileName(path).StartsWith("voicemeeter", StringComparison.OrdinalIgnoreCase)) return false;
            key = AppKey.Of(path);
            if (!_appNames.TryGetValue(key, out var n)) _appNames[key] = n = (Native.ProductName(path), path);
            name = n.Name;
        }
        list.Add(new Sess { Control = c, Key = key, Pid = pid });
        bool playing = c.State == AudioSessionState.AudioSessionStateActive;
        if (apps.TryGetValue(key, out var have)) { apps[key] = have with { Playing = have.Playing || playing }; return true; }

        if (!_routes.TryGetValue(key, out var route) && pid != 0)
        {
            try { route = Policy.GetAppOutput(pid); } catch (Exception e) when (e is COMException or EntryPointNotFoundException) { }
            _routes[key] = route;
        }
        lock (_s)
        {
            float vol = _s.Ducked.TryGetValue(key, out float original) ? original : c.SimpleAudioVolume.Volume;
            apps[key] = new AppInfo(key, name, path, vol, c.SimpleAudioVolume.Mute, route, _s.PriorityApps.Contains(key), playing);
        }
        return true;
    }

    /// <summary>Baixa as outras aplicações enquanto uma prioritária (por exemplo, uma chamada) tem som.</summary>
    void Duck()
    {
        List<string> first; int percent;
        lock (_s) { first = _s.PriorityApps.ToList(); percent = _s.DuckPercent; }
        if (first.Count == 0) { if (_duck < 1) EndDuck(); return; }
        long now = Environment.TickCount64;
        if (_sessions.Any(s => first.Contains(s.Key) && Peak(s) > 0.008f)) _voiceUntil = now + 1200;
        float target = now < _voiceUntil ? percent / 100f : 1;
        if (_duck == target && (target == 1 || _sessions.All(s => first.Contains(s.Key) || _s.Ducked.ContainsKey(s.Key)))) return;

        bool added = false;
        lock (_s)
            foreach (var s in _sessions.Where(s => !first.Contains(s.Key) && !_s.Ducked.ContainsKey(s.Key)))
                Try(() => { _s.Ducked[s.Key] = s.Control.SimpleAudioVolume.Volume; added = true; });
        if (added) SaveNow();

        _duck = target < _duck ? Math.Max(target, _duck - 0.12f) : Math.Min(target, _duck + 0.04f);
        ApplyDuck();
        if (_duck == 1) EndDuck();
    }

    void ApplyDuck()
    {
        lock (_s)
            foreach (var s in _sessions)
                if (_s.Ducked.TryGetValue(s.Key, out float v)) Try(() => s.Control.SimpleAudioVolume.Volume = v * _duck);
    }

    void EndDuck()
    {
        _duck = 1;
        ApplyDuck();
        lock (_s) _s.Ducked.Clear();
        Touch();
    }

    // ---------------------------------------------------------------- medidores e estado

    static float Peak(Sess s) { try { return s.Control.AudioMeterInformation.MasterPeakValue; } catch (COMException) { return 0; } }
    static float Peak(Dev d) { try { return d.Device.AudioMeterInformation.MasterPeakValue; } catch (COMException) { return 0; } }

    void Meters()
    {
        if (!Visible) return;
        foreach (var d in _outs)
        {
            if (d.Virtual && d.Id != _defaultOut) continue;
            float p = Peak(d);
            _levels[d.Id] = p;
            if (d.Id == _defaultOut) _levels[GeneralKey] = p;
        }
        foreach (var d in _mics) if (d.Id == _defaultMic) _levels[MicKey] = Peak(d);
        foreach (var g in _sessions.GroupBy(s => s.Key)) _levels[AppPrefix + g.Key] = g.Max(Peak);
    }

    void Publish()
    {
        var (vol, mute) = General();
        var lanes = _laneView;
        OutputInfo Info(Dev d)
        {
            string? problem = lanes.GetValueOrDefault(d.Id) is { State: LaneState.Failed } l ? l.Error : null;
            return new(d.Id, Label(d), d.Kind, IsOn(d.Id), d.Volume, d.Mute, problem);
        }
        var mic = _mics.FirstOrDefault(m => m.Id == _defaultMic);
        bool want; lock (_s) want = _s.MixerOn;
        bool blocked = _voicemeeter && (_mixer == null ? want : lanes.Values.Any(l => l.State == LaneState.Failed && l.Busy));
        string? problem = blocked ? "O Voicemeeter está aberto e fica com as saídas só para ele. Com um clique, a Régua copia o teu equalizador, fecha-o e passa a tratar do som."
            : _problem != null && want ? _problem
            : _mixer?.Failed == true ? "A saída emprestada não responde. Escolhe outra nas Definições."
            : lanes.Values.Any(l => l.State == LaneState.Failed && l.Busy) ? "Outra aplicação prendeu uma das saídas só para ela. Fecha-a ou ouve noutra."
            : null;
        List<Scene> scenes; string? entry;
        lock (_s) { scenes = _s.Scenes.ToList(); entry = _s.EntryId; }
        Current = new Snapshot(_mixer != null, problem, vol, mute, entry,
            VisibleOutputs().Select(Info).ToList(),
            _outs.Select(d => new OutputInfo(d.Id, d.Name, d.Kind, false, 0, false, null)).ToList(),
            _mics.Where(m => !m.Virtual || m.Id == _defaultMic).Select(m => new MicInfo(m.Id, Names.Short(m.Name))).ToList(),
            _defaultMic, mic?.Volume ?? 0, mic?.Mute ?? false, _apps.ToList(), scenes, blocked);
    }
}
