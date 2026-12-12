using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace Regua.Model;

public sealed record Release(Version Version, string Url, string Sha256);

/// <summary>
/// Procura versões novas no GitHub e descarrega o instalador. Só o corre se a impressão
/// digital do ficheiro for a que o GitHub publicou. Não envia nada sobre a pessoa.
/// </summary>
public sealed class Updater
{
    const string Api = "https://api.github.com/repos/afonsoribeirodev/regua/releases/latest";
    const string Files = "https://github.com/afonsoribeirodev/regua/releases/download/";
    public const string Page = "https://github.com/afonsoribeirodev/regua/releases/latest";

    static string Folder => Environment.GetEnvironmentVariable("REGUA_DATA") is { } d ? Path.Combine(d, "atualizacao")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Regua", "atualizacao");
    static string Setup => Path.Combine(Folder, "Regua-Instalar.exe");
    static string Note => Path.Combine(Folder, "versao.json");

    public static Version Current => Short(typeof(Updater).Assembly.GetName().Version!);
    /// <summary>A versão portátil não tem desinstalador ao lado; essa só avisa, não se substitui.</summary>
    public static bool Installed => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>Versão nova encontrada. Na instalada, já está descarregada e confirmada.</summary>
    public Release? Ready { get; private set; }
    bool _busy;

    /// <summary>Devolve false se não conseguiu perguntar ao GitHub ou descarregar.</summary>
    public async Task<bool> Check()
    {
        if (_busy) return true;
        _busy = true;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Regua");
            var found = Parse(await http.GetStringAsync(Api), Current);
            if (found == null || found == Ready) return true;
            if (Installed && Pending() != found) await Download(http, found);
            Ready = found;
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Log.Write("Atualização: " + e.Message);
            return false;
        }
        finally { _busy = false; }
    }

    static async Task Download(HttpClient http, Release r)
    {
        Directory.CreateDirectory(Folder);
        File.Delete(Note);
        string tmp = Setup + ".tmp";
        using (var from = await http.GetStreamAsync(r.Url))
        using (var to = File.Create(tmp)) await from.CopyToAsync(to);
        if (await Task.Run(() => Hash(tmp)) != r.Sha256)
        {
            File.Delete(tmp);
            throw new InvalidDataException("o ficheiro descarregado não é o que foi publicado.");
        }
        File.Move(tmp, Setup, true);
        File.WriteAllText(Note, JsonSerializer.Serialize(r));
    }

    /// <summary>Versão mais recente do que a atual, ou null. Ignora o que não venha deste repositório ou não traga impressão digital.</summary>
    public static Release? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("tag_name", out var tag) || !root.TryGetProperty("assets", out var assets)) return null;
        if (!Version.TryParse(tag.GetString()?.TrimStart('v'), out var v) || Short(v) <= Short(current)) return null;
        foreach (var a in assets.EnumerateArray())
        {
            string Get(string n) => a.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";
            string url = Get("browser_download_url"), digest = Get("digest");
            if (Get("name") != "Regua-Instalar.exe" || !url.StartsWith(Files, StringComparison.Ordinal)) continue;
            if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71) continue;
            return new Release(Short(v), url, digest[7..].ToLowerInvariant());
        }
        return null;
    }

    static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    static string Hash(string file)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>Instalador já descarregado para uma versão mais recente do que esta.</summary>
    static Release? Pending()
    {
        try
        {
            if (!File.Exists(Note) || !File.Exists(Setup)) return null;
            var r = JsonSerializer.Deserialize<Release>(File.ReadAllText(Note));
            return r != null && r.Version > Current ? r : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>
    /// Corre o instalador descarregado, que fecha a Régua, a substitui e a volta a abrir.
    /// Cada descarga só é tentada uma vez, para uma instalação falhada não se repetir em cada arranque.
    /// </summary>
    public static bool Install(bool tray)
    {
        if (!Installed || Pending() is not { } r) return false;
        try
        {
            File.Delete(Note);
            if (Hash(Setup) != r.Sha256) return false;
            Process.Start(new ProcessStartInfo(Setup, $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /ABRIR={(tray ? "bandeja" : "janela")}") { UseShellExecute = false });
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Write("Atualização: " + e.Message);
            return false;
        }
    }
}
