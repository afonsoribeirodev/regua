using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;

namespace Regua.Audio;

/// <summary>Interfaces do Windows sem API pública: dispositivo predefinido e saída por aplicação.</summary>
static unsafe class Policy
{
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat();
        void GetProcessingPeriod(); void SetProcessingPeriod(); void GetShareMode(); void SetShareMode();
        void GetPropertyValue(); void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Role role);
    }

    public static void SetDefault(string id, bool communications)
    {
        var p = (IPolicyConfig)new PolicyConfigClient();
        Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, Role.Console));
        Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, Role.Multimedia));
        if (communications) Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, Role.Communications));
        Marshal.ReleaseComObject(p);
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
    [DllImport("combase.dll")] static extern char* WindowsGetStringRawBuffer(IntPtr h, out uint len);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, in Guid iid, out IntPtr factory);

    const string Prefix = @"\\?\SWD#MMDEVAPI#", RenderSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    static IntPtr _factory;

    // IUnknown (3) + IInspectable (3) + 19 métodos que não usamos.
    const int SetSlot = 25, GetSlot = 26;

    static IntPtr Factory()
    {
        if (_factory != IntPtr.Zero) return _factory;
        const string cls = "Windows.Media.Internal.AudioPolicyConfig";
        Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out var h));
        try
        {
            int hr = 0;
            foreach (var iid in new[] { "ab3d4648-e242-459f-b02f-541c70306324", "2a59116d-6c4f-45e0-a74f-707e3fef9258" })
                if ((hr = RoGetActivationFactory(h, new Guid(iid), out _factory)) >= 0) return _factory;
            throw Marshal.GetExceptionForHR(hr)!;
        }
        finally { WindowsDeleteString(h); }
    }

    /// <summary>Escolhe a saída de um processo. Nulo devolve-o ao dispositivo predefinido.</summary>
    public static void SetAppOutput(uint pid, string? deviceId)
    {
        var f = Factory();
        IntPtr h = IntPtr.Zero;
        if (deviceId != null)
        {
            string full = Prefix + deviceId + RenderSuffix;
            Marshal.ThrowExceptionForHR(WindowsCreateString(full, full.Length, out h));
        }
        try
        {
            var set = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr, int>)(*(void***)f)[SetSlot];
            foreach (var role in new[] { Role.Console, Role.Multimedia })
                Marshal.ThrowExceptionForHR(set(f, pid, (int)DataFlow.Render, (int)role, h));
        }
        finally { if (h != IntPtr.Zero) WindowsDeleteString(h); }
    }

    public static string? GetAppOutput(uint pid)
    {
        var f = Factory();
        var get = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, int, IntPtr*, int>)(*(void***)f)[GetSlot];
        IntPtr h = IntPtr.Zero;
        if (get(f, pid, (int)DataFlow.Render, (int)Role.Multimedia, &h) < 0 || h == IntPtr.Zero) return null;
        try
        {
            string s = new(WindowsGetStringRawBuffer(h, out uint len), 0, (int)len);
            if (!s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
            s = s[Prefix.Length..];
            int end = s.LastIndexOf("#{", StringComparison.Ordinal);
            return end > 0 ? s[..end] : s;
        }
        finally { WindowsDeleteString(h); }
    }
}

static class Native
{
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] public static extern IntPtr AvSetMmThreadCharacteristicsW(string task, ref int index);
    [DllImport("avrt.dll")] public static extern bool AvRevertMmThreadCharacteristics(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);

    public static string? ProcessPath(uint pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry
    {
        public int Size, Usage; public uint Pid; public IntPtr Heap; public uint Module; public int Threads; public uint Parent; public int Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string File;
    }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref ProcessEntry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref ProcessEntry e);

    /// <summary>Muitas aplicações tocam por um Edge embutido; devolve a que o abriu.</summary>
    public static string? AppPath(uint pid)
    {
        string? path = ProcessPath(pid);
        if (path == null || !IsWebView(path)) return path;
        var parents = new System.Collections.Generic.Dictionary<uint, uint>();
        IntPtr h = CreateToolhelp32Snapshot(2, 0);
        if (h == new IntPtr(-1)) return path;
        try
        {
            var e = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (bool ok = Process32FirstW(h, ref e); ok; ok = Process32NextW(h, ref e)) parents[e.Pid] = e.Parent;
        }
        finally { CloseHandle(h); }
        for (int i = 0; i < 5 && parents.TryGetValue(pid, out pid); i++)
            if (ProcessPath(pid) is { } p && !IsWebView(p)) return p;
        return path;
    }
    static bool IsWebView(string path) => path.EndsWith("\\msedgewebview2.exe", StringComparison.OrdinalIgnoreCase);

    public static string ProductName(string path)
    {
        try
        {
            var d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(d)) return d;
        }
        catch (Exception e) when (e is System.IO.IOException or Win32Exception) { }
        return System.IO.Path.GetFileNameWithoutExtension(path);
    }
}
