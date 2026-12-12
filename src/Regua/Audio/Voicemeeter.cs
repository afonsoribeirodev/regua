using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Regua.Dsp;
using Regua.Model;

namespace Regua.Audio;

public sealed record VoicemeeterBus(string DeviceName, bool Swap, bool Mono, bool EqOn, bool Mute, EqCurve Curve);

/// <summary>Lê a afinação do Voicemeeter aberto e, quando a pessoa o pede, fecha-o.</summary>
static class Voicemeeter
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Simple();
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] delegate int GetF(string name, out float v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] delegate int GetS(string name, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder v);

    /// <summary>O "Q" do Voicemeeter usa outra escala; esta relação foi medida na curva que ele desenha.</summary>
    internal static double RealQ(double q, double gainDb) => q / 2 * Math.Pow(10, -Math.Abs(gainDb) / 40);

    static string? DllPath()
    {
        string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"VB\Voicemeeter\VoicemeeterRemote64.dll");
        return File.Exists(p) ? p : null;
    }

    public static bool Running()
    {
#if DEBUG
        // Para testar o misturador sem fechar o Voicemeeter de quem está a programar.
        if (Environment.GetEnvironmentVariable("REGUA_SEM_VM") != null) return false;
#endif
        foreach (var n in new[] { "voicemeeter", "voicemeeterpro", "voicemeeter8", "voicemeeter_x64", "voicemeeterpro_x64", "voicemeeter8x64" })
        {
            var ps = System.Diagnostics.Process.GetProcessesByName(n);
            foreach (var p in ps) p.Dispose();
            if (ps.Length > 0) return true;
        }
        return false;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] delegate int SetF(string name, float v);

    public static void Close()
    {
        if (DllPath() is not { } path) return;
        IntPtr lib = NativeLibrary.Load(path);
        T F<T>(string n) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, n));
        try
        {
            if (F<Simple>("VBVMR_Login")() != 0) return;
            F<SetF>("VBVMR_SetParameterFloat")("Command.Shutdown", 1);
            Thread.Sleep(500);
            F<Simple>("VBVMR_Logout")();
        }
        finally { NativeLibrary.Free(lib); }
    }

    public static List<VoicemeeterBus> Read()
    {
        var result = new List<VoicemeeterBus>();
        if (DllPath() is not { } path) return result;
        IntPtr lib = NativeLibrary.Load(path);
        T F<T>(string n) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, n));
        try
        {
            if (F<Simple>("VBVMR_Login")() != 0) return result;
            try
            {
                var dirty = F<Simple>("VBVMR_IsParametersDirty");
                var getF = F<GetF>("VBVMR_GetParameterFloat");
                var getS = F<GetS>("VBVMR_GetParameterStringW");
                for (int i = 0; i < 20; i++) { dirty(); Thread.Sleep(20); }
                double V(string n) => getF(n, out float v) == 0 ? v : 0;

                for (int bus = 0; bus < 5; bus++)
                {
                    var sb = new StringBuilder(1024);
                    if (getS($"Bus[{bus}].device.name", sb) != 0 || sb.Length == 0) continue;
                    var curve = new EqCurve();
                    for (int cell = 0; cell < 6; cell++)
                    {
                        string c = $"Bus[{bus}].EQ.channel[0].cell[{cell}].";
                        var type = (int)V(c + "type") switch
                        {
                            1 => FilterType.Notch, 3 => FilterType.HighCut, 4 => FilterType.LowCut,
                            5 => FilterType.LowShelf, 6 => FilterType.HighShelf, _ => FilterType.Peak,
                        };
                        curve.Bands.Add(new EqBand
                        {
                            On = V(c + "on") > 0, Type = type,
                            Freq = Math.Clamp(V(c + "f"), 20, 20000),
                            Gain = Math.Clamp(Math.Round(V(c + "gain"), 1), -24, 18),
                            Q = Math.Clamp(Math.Round(RealQ(V(c + "q"), V(c + "gain")), 2), 0.1, 40),
                        });
                    }
                    int mono = (int)V($"Bus[{bus}].mono");
                    result.Add(new VoicemeeterBus(sb.ToString(), mono == 2, mono == 1, V($"Bus[{bus}].EQ.on") > 0, V($"Bus[{bus}].Mute") > 0, curve));
                }
            }
            finally { F<Simple>("VBVMR_Logout")(); }
        }
        finally { NativeLibrary.Free(lib); }
        return result;
    }
}
