using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Xml.Linq;
using Regua.Model;

namespace Regua.Ui;

public sealed record CatalogApp(string Key, string Name, string Icon);

/// <summary>Aplicações instaladas, tal como aparecem no menu Iniciar.</summary>
static class Catalog
{
    /// <summary>O Windows só entrega esta lista a uma tarefa STA; fora da janela, para ela não prender.</summary>
    public static Task<T> Background<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() => { try { done.SetResult(work()); } catch (Exception e) { done.SetException(e); } }) { IsBackground = true, Name = "Aplicações" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task;
    }

    public static List<CatalogApp> Load()
    {
        var found = new Dictionary<string, CatalogApp>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
        {
            try
            {
                string name = item.Name, id = item.Path;
                string Prop(string p) => item.ExtendedProperty(p) as string ?? "";
                string? key = KeyOf(name, Prop("System.Link.TargetParsingPath"), Prop("System.Link.Arguments"), Prop("System.AppUserModel.PackageInstallPath"));
                if (key == null) continue;
                // O mesmo programa pode ter vários atalhos; o nome mais curto é o principal.
                if (!found.TryGetValue(key, out var have) || name.Length < have.Name.Length) found[key] = new(key, name, @"shell:AppsFolder\" + id);
            }
            catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        }
        return found.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";

    public static string? KeyOf(string name, string target, string args, string package)
    {
        if (package.Length > 0)
        {
            if (package.StartsWith(Windows, StringComparison.OrdinalIgnoreCase) || !HasProgram(package)) return null;
            return AppKey.Of(package + "\\x");
        }
        if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || target.StartsWith(Windows, StringComparison.OrdinalIgnoreCase)) return null;
        string file = Path.GetFileName(target).ToLowerInvariant();
        // Instalações feitas por "Update.exe --processStart Nome.exe".
        if (file == "update.exe" && Regex.Match(args, @"--processStart[ =]""?([^""]+?\.exe)", RegexOptions.IgnoreCase) is { Success: true } m) target = file = m.Groups[1].Value.ToLowerInvariant();
        if (file is "regua.exe" or "chrome_proxy.exe" or "update.exe" || file.StartsWith("voicemeeter") || file.StartsWith("unins")) return null;
        if (name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Desinstalar", StringComparison.OrdinalIgnoreCase)) return null;
        return AppKey.Of(target);
    }

    /// <summary>Algumas "aplicações" da Store são só páginas abertas no Edge: o som delas é o do Edge.</summary>
    static bool HasProgram(string package)
    {
        try { return XDocument.Load(Path.Combine(package, "AppxManifest.xml")).Descendants().Any(e => e.Name.LocalName == "Application" && e.Attribute("Executable") != null); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return true; }
    }
}

/// <summary>Uma linha da página de escolher aplicações.</summary>
public sealed class AppChoice : System.ComponentModel.INotifyPropertyChanged
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? IconPath { get; init; }
    ImageSource? _icon;
    public ImageSource? Icon { get => _icon; set { _icon = value; PropertyChanged?.Invoke(this, new(nameof(Icon))); } }
    bool _on;
    public bool On { get => _on; set { _on = value; PropertyChanged?.Invoke(this, new(nameof(On))); } }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
