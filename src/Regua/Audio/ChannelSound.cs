using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Regua.Audio;

/// <summary>Um toque à esquerda e dois à direita, para confirmar que os canais não estão trocados.</summary>
static class ChannelSound
{
    internal static float[] Build()
    {
        var s = new float[48000 * 3];       // 1,5 s em estéreo
        void Beep(double at, int channel, double freq)
        {
            int start = (int)(at * 48000), len = 48000 / 5;
            for (int i = 0; i < len; i++)
            {
                double env = Math.Min(1, i / 480.0) * Math.Exp(-5.0 * i / len);
                s[(start + i) * 2 + channel] += (float)(0.25 * env * Math.Sin(2 * Math.PI * freq * i / 48000));
            }
        }
        Beep(0.1, 0, 523);
        Beep(0.8, 1, 659);
        Beep(1.05, 1, 659);
        return s;
    }

    public static Task Play() => Task.Run(() =>
    {
        var data = Build();
        var bytes = new byte[data.Length * 4];
        Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
        using var src = new RawSourceWaveStream(new MemoryStream(bytes), Lane.Format);
        using var output = new WasapiOut(AudioClientShareMode.Shared, true, 60);
        using var done = new ManualResetEventSlim();
        output.PlaybackStopped += (_, _) => done.Set();
        output.Init(src);
        output.Play();
        done.Wait(4000);
    });
}
