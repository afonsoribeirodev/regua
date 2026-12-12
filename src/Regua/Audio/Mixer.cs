using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using Regua.Dsp;
using Regua.Model;

namespace Regua.Audio;

/// <summary>
/// Captura o que o Windows envia para a entrada (uma saída que ninguém ouve)
/// e distribui-o pelas saídas escolhidas.
/// </summary>
sealed class Mixer : IDisposable
{
    readonly string _entryId;
    readonly Thread _thread;
    readonly ManualResetEvent _stop = new(false);
    readonly Leveler _leveler = new(Lane.Rate);
    readonly Dictionary<string, Lane> _lanes = new();
    volatile Lane[] _active = Array.Empty<Lane>();
    float _gainNow = 1;

    public volatile bool Muted;
    /// <summary>Volume a aplicar aqui, só quando o dispositivo de entrada não o aplica sozinho.</summary>
    public volatile float Gain = 1;
    public volatile bool Failed;
    public bool Leveling { get => _leveler.On; set => _leveler.On = value; }
    public double VolumeDb { set => _leveler.OffsetDb = Math.Max(-60, value); }

    public Mixer(string entryId)
    {
        _entryId = entryId;
        _thread = new Thread(Run) { IsBackground = true, Name = "Entrada", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public Lane? Find(string id) => _lanes.GetValueOrDefault(id);

    /// <summary>Faz coincidir as saídas a tocar com as pedidas.</summary>
    public void SetOutputs(IReadOnlyCollection<OutputPrefs> wanted)
    {
        var gone = _lanes.Keys.Except(wanted.Select(w => w.Id)).ToList();
        var dead = gone.Select(g => _lanes[g]).ToList();
        foreach (var g in gone) _lanes.Remove(g);
        foreach (var w in wanted)
            if (!_lanes.ContainsKey(w.Id)) _lanes[w.Id] = new Lane(w.Id, w);
        _active = _lanes.Values.ToArray();
        foreach (var d in dead) d.Dispose();
    }

    void Run()
    {
        int task = 0;
        Native.AvSetMmThreadCharacteristicsW("Pro Audio", ref task);
        while (!_stop.WaitOne(0))
        {
            try { Capture(); }
            catch (Exception e)
            {
                if (!Failed) Log.Write("Entrada: " + e.Message);
                Failed = true;
                _stop.WaitOne(1500);
            }
        }
    }

    unsafe void Capture()
    {
        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDevice(_entryId);
        using var keep = dev.AudioClient;       // silêncio contínuo: mantém o relógio do dispositivo a andar
        using var loop = dev.AudioClient;
        using var tick = new AutoResetEvent(false);
        keep.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | Lane.Convert, 400000, 0, Lane.Format, Guid.Empty);
        keep.SetEventHandle(tick.SafeWaitHandle.DangerousGetHandle());
        loop.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback | Lane.Convert, 2000000, 0, Lane.Format, Guid.Empty);
        var render = keep.AudioRenderClient;
        var capture = loop.AudioCaptureClient;
        int size = keep.BufferSize;
        var block = new float[9600];
        loop.Start();
        keep.Start();
        Failed = false;
        var waits = new WaitHandle[] { _stop, tick };
        try
        {
            while (true)
            {
                int w = WaitHandle.WaitAny(waits, 2000);
                if (w == 0) return;
                if (w == WaitHandle.WaitTimeout) throw new TimeoutException("A entrada deixou de responder");
                int free = size - keep.CurrentPadding;
                if (free > 0) { render.GetBuffer(free); render.ReleaseBuffer(free, AudioClientBufferFlags.Silent); }

                while (capture.GetNextPacketSize() > 0)
                {
                    var ptr = capture.GetBuffer(out int frames, out var flags);
                    if (block.Length < frames * 2) block = new float[frames * 2];
                    var span = block.AsSpan(0, frames * 2);
                    if ((flags & AudioClientBufferFlags.Silent) != 0) span.Clear();
                    else new Span<float>((void*)ptr, frames * 2).CopyTo(span);
                    capture.ReleaseBuffer(frames);
                    Process(span);
                }
            }
        }
        finally
        {
            try { keep.Stop(); loop.Stop(); } catch (COMException) { }
        }
    }

    void Process(Span<float> span)
    {
        _leveler.Process(span);
        float target = Muted ? 0 : Gain;
        for (int i = 0; i < span.Length; i += 2)
        {
            _gainNow += (target - _gainNow) * 0.004f;
            span[i] *= _gainNow;
            span[i + 1] *= _gainNow;
        }
        foreach (var lane in _active) lane.Push(span);
    }

    public void Dispose()
    {
        _active = Array.Empty<Lane>();
        _stop.Set();
        _thread.Join(1500);
        foreach (var l in _lanes.Values) l.Dispose();
        _lanes.Clear();
    }
}
