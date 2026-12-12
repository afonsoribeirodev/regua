using System;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Regua.Dsp;
using Regua.Model;

namespace Regua.Audio;

enum LaneState { Starting, Playing, Failed }

/// <summary>Uma saída de som: lê da fila, trata o som e entrega-o ao dispositivo.</summary>
sealed class Lane : IDisposable
{
    public const int Rate = 48000;
    public static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
    public const AudioClientStreamFlags Convert = AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;

    const uint InUse = 0x8889000A;

    readonly string _deviceId;
    readonly Thread _thread;
    readonly ManualResetEvent _stop = new(false);
    readonly Equalizer _eq = new(Rate);
    readonly Limiter _limiter = new(Rate);
    readonly StereoRing _ring = new();
    volatile Shape _shape = new(1, 0, 0, 1);
    double _ll = 1, _lr, _rl, _rr = 1;

    sealed record Shape(double LL, double LR, double RL, double RR);

    public Spectrum Spectrum { get; } = new();
    public volatile LaneState State = LaneState.Starting;
    public string? Error { get; private set; }
    public bool Busy { get; private set; }
    public int Underruns => _ring.Underruns;
    public int DelaySamples => _ring.Target;

    public Lane(string deviceId, OutputPrefs prefs)
    {
        _deviceId = deviceId;
        Apply(prefs);
        _thread = new Thread(Run) { IsBackground = true, Name = "Saída", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Apply(OutputPrefs p)
    {
        _eq.Set(p.Sound());
        _ring.Target = 1440 + (int)(Math.Clamp(p.DelayMs, 0, 500) * Rate / 1000);
        _shape = Matrix(p);
    }

    static Shape Matrix(OutputPrefs p)
    {
        double bl = Math.Min(1, 1 - p.Balance), br = Math.Min(1, 1 + p.Balance);
        if (p.Mono) return new Shape(0.5 * bl, 0.5 * bl, 0.5 * br, 0.5 * br);
        return p.Swap ? new Shape(0, bl, br, 0) : new Shape(bl, 0, 0, br);
    }

    public void Push(ReadOnlySpan<float> block) => _ring.Write(block);

    void Fill(Span<float> buf)
    {
        _ring.Read(buf);
        var s = _shape;
        for (int i = 0; i < buf.Length; i += 2)
        {
            _ll += (s.LL - _ll) * 0.004; _lr += (s.LR - _lr) * 0.004;
            _rl += (s.RL - _rl) * 0.004; _rr += (s.RR - _rr) * 0.004;
            double l = buf[i], r = buf[i + 1];
            buf[i] = (float)(l * _ll + r * _lr);
            buf[i + 1] = (float)(l * _rl + r * _rr);
        }
        _eq.Process(buf);
        _limiter.Process(buf);
        Spectrum.Feed(buf);
    }

    void Run()
    {
        int task = 0;
        IntPtr mm = Native.AvSetMmThreadCharacteristicsW("Pro Audio", ref task);
        while (!_stop.WaitOne(0))
        {
            try { Play(); }
            catch (Exception e)
            {
                Error = Explain(e);
                Busy = (uint)e.HResult == InUse;
                if (State != LaneState.Failed) Log.Write($"Saída {_deviceId}: {e.Message}");
                State = LaneState.Failed;
                _stop.WaitOne(2000);
            }
        }
        if (Underruns > 0) Log.Write($"Saída {_deviceId}: {Underruns} falhas, atraso final {DelaySamples / 48.0:0} ms");
        if (mm != IntPtr.Zero) Native.AvRevertMmThreadCharacteristics(mm);
    }

    static string Explain(Exception e) => (uint)e.HResult switch
    {
        InUse => Voicemeeter.Running() ? "Ocupada pelo Voicemeeter" : "Ocupada por outra aplicação",
        0x88890004 => "O dispositivo foi desligado",
        _ => "Não foi possível abrir o dispositivo",
    };

    unsafe void Play()
    {
        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDevice(_deviceId);
        using var client = dev.AudioClient;
        using var ready = new AutoResetEvent(false);
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | Convert, 300000, 0, Format, Guid.Empty);
        client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
        int size = client.BufferSize;
        var render = client.AudioRenderClient;
        // Manter o buffer do dispositivo curto: basta um período e meio de folga.
        int period = (int)(client.DefaultDevicePeriod * Rate / 10_000_000);
        int want = Math.Min(size, Math.Max(period * 2, 960));
        render.GetBuffer(want);
        render.ReleaseBuffer(want, AudioClientBufferFlags.Silent);
        client.Start();
        State = LaneState.Playing;
        Error = null;
        var waits = new WaitHandle[] { _stop, ready };
        try
        {
            while (true)
            {
                int w = WaitHandle.WaitAny(waits, 2000);
                if (w == 0) return;
                if (w == WaitHandle.WaitTimeout) throw new TimeoutException("O dispositivo deixou de responder");
                int frames = want - client.CurrentPadding;
                if (frames <= 0) continue;
                var ptr = render.GetBuffer(frames);
                Fill(new Span<float>((void*)ptr, frames * 2));
                render.ReleaseBuffer(frames, AudioClientBufferFlags.None);
            }
        }
        finally { try { client.Stop(); } catch (COMException) { } }
    }

    public void Dispose()
    {
        _stop.Set();
        _thread.Join(1500);
    }
}
