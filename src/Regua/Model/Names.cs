using System;
using System.Linq;

namespace Regua.Model;

/// <summary>Troca os nomes técnicos do Windows por nomes do dia a dia. A pessoa pode sempre pôr o seu.</summary>
public static class Names
{
    static readonly string[] Cards = { "High Definition Audio", "Realtek", "USB Audio", "NVIDIA", "AMD", "Intel", "VB-Audio" };

    /// <summary>"Auscultadores (WF-C510)" passa a "WF-C510"; placas genéricas ficam com a primeira parte.</summary>
    public static string Short(string name)
    {
        var (outer, inner) = Split(name);
        return inner.Length == 0 || IsCard(inner) ? outer : inner;
    }

    public static string Output(string name)
    {
        var (outer, inner) = Split(name);
        if (inner.Length == 0) return name;
        if (inner.Contains("mic", StringComparison.OrdinalIgnoreCase) && !IsCard(inner)) return "Fones do microfone";
        if (!IsCard(inner)) return inner;
        if (inner.Contains("NVIDIA") || inner.Contains("AMD")) return "Monitor " + outer;
        return outer switch
        {
            "Altifalantes" or "Speakers" => "Colunas",
            "Auscultadores" or "Headphones" or "Auricular" => "Fones de fio",
            _ => outer,
        };
    }

    static bool IsCard(string inner) => Cards.Any(c => inner.Contains(c, StringComparison.OrdinalIgnoreCase));

    static (string Outer, string Inner) Split(string name)
    {
        int a = name.IndexOf(" (", StringComparison.Ordinal);
        return a > 0 && name.EndsWith(')') ? (name[..a], name[(a + 2)..^1]) : (name, "");
    }
}
