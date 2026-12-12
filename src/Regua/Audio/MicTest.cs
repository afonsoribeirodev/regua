using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Regua.Audio;

/// <summary>Grava uns segundos do microfone e reproduz, sem guardar nada em disco.</summary>
static class MicTest
{
    public static Task Run(string micId, int seconds, Action playing) => Task.Run(() =>
    {
        using var en = new MMDeviceEnumerator();
        using var mic = en.GetDevice(micId);
        using var data = new MemoryStream();
        using var cap = new WasapiCapture(mic);
        var format = cap.WaveFormat;
        cap.DataAvailable += (_, e) => data.Write(e.Buffer, 0, e.BytesRecorded);
        using var stopped = new ManualResetEventSlim();
        cap.RecordingStopped += (_, _) => stopped.Set();
        cap.StartRecording();
        Thread.Sleep(seconds * 1000);
        cap.StopRecording();
        stopped.Wait(2000);

        playing();
        data.Position = 0;
        using var src = new RawSourceWaveStream(data, format);
        using var output = new WasapiOut(AudioClientShareMode.Shared, true, 60);
        using var done = new ManualResetEventSlim();
        output.PlaybackStopped += (_, _) => done.Set();
        output.Init(src);
        output.Play();
        done.Wait((seconds + 2) * 1000);
    });
}
