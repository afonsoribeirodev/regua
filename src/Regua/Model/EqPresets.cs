using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Regua.Dsp;

namespace Regua.Model;

public static class EqPresets
{
    static EqBand P(double f, double g = 0, double q = 1) => new() { Freq = f, Gain = g, Q = q };
    static EqBand T(FilterType t, double f, double g = 0) => new() { Type = t, Freq = f, Gain = g, Q = 0.71 };
    static EqCurve Make(double pre, params EqBand[] b) => new() { Preamp = pre, Bands = b.ToList() };
    const FilterType Low = FilterType.LowShelf, High = FilterType.HighShelf;

    public static EqCurve Flat() => Make(0, T(Low, 80), P(200), P(600), P(2000), P(6000), T(High, 10000));

    public static readonly IReadOnlyList<(string Name, Func<EqCurve> Make)> All = new (string, Func<EqCurve>)[]
    {
        ("Plano", Flat),
        ("Mais graves", () => Make(-5, T(Low, 95, 5), P(250, -1.5), P(600), P(2000), P(6000), T(High, 10000, 1))),
        ("Menos graves", () => Make(0, T(Low, 140, -5), P(250, -1.5), P(600), P(2000), P(6000), T(High, 10000))),
        ("Vozes nítidas", () => Make(-3, T(Low, 120, -4), P(300, -2), P(1000), P(2800, 3, 0.9), P(6000), T(High, 10000))),
        ("Agudos suaves", () => Make(0, T(Low, 80), P(200), P(600), P(3500, -2, 1.2), P(7000, -3, 1.5), T(High, 10000, -3))),
        ("Colunas pequenas", () => Make(-4, T(FilterType.LowCut, 60), P(130, 4, 0.9), P(400, -2), P(2500, 1), P(6000), T(High, 10000, 2))),
    };

    static readonly Regex Filter = new(
        @"Filter\s*\d*\s*:\s*ON\s+(?<t>[A-Z]+)(?:\s+Q)?\s+Fc\s+(?<f>[\d.]+)\s*(?<k>k)?Hz(?:\s+Gain\s+(?<g>[-+]?[\d.]+)\s*dB)?(?:\s+Q\s+(?<q>[\d.]+))?",
        RegexOptions.IgnoreCase);
    static readonly Regex Pre = new(@"Preamp\s*:\s*(?<g>[-+]?[\d.]+)\s*dB", RegexOptions.IgnoreCase);

    /// <summary>Lê perfis no formato do Equalizer APO, o mesmo que o AutoEq publica.</summary>
    public static EqCurve? Import(string text)
    {
        static double N(Group g, double missing) =>
            g.Success && double.TryParse(g.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : missing;

        var curve = new EqCurve();
        foreach (var line in text.Split('\n'))
        {
            var m = Pre.Match(line);
            if (m.Success) { curve.Preamp = Math.Clamp(N(m.Groups["g"], 0), -24, 12); continue; }
            m = Filter.Match(line);
            if (!m.Success || curve.Bands.Count == Equalizer.MaxBands) continue;
            FilterType? type = m.Groups["t"].Value.ToUpperInvariant() switch
            {
                "PK" or "PEQ" => FilterType.Peak,
                "LS" or "LSC" or "LSQ" => FilterType.LowShelf,
                "HS" or "HSC" or "HSQ" => FilterType.HighShelf,
                "HP" or "HPQ" => FilterType.LowCut,
                "LP" or "LPQ" => FilterType.HighCut,
                "NO" => FilterType.Notch,
                _ => null,
            };
            if (type == null) continue;
            curve.Bands.Add(new EqBand
            {
                Type = type.Value,
                Freq = Math.Clamp(N(m.Groups["f"], 1000) * (m.Groups["k"].Success ? 1000 : 1), 20, 20000),
                Gain = Math.Clamp(N(m.Groups["g"], 0), -24, 18),
                Q = Math.Clamp(N(m.Groups["q"], 0.71), 0.1, 40),
            });
        }
        return curve.Bands.Count > 0 ? curve : null;
    }

    public static string Export(EqCurve c)
    {
        var sb = new StringBuilder();
        sb.AppendLine(FormattableString.Invariant($"Preamp: {c.Preamp:0.0} dB"));
        int i = 1;
        foreach (var b in c.Bands)
        {
            string t = b.Type switch
            {
                FilterType.LowShelf => "LSC", FilterType.HighShelf => "HSC", FilterType.LowCut => "HPQ",
                FilterType.HighCut => "LPQ", FilterType.Notch => "NO", _ => "PK",
            };
            string gain = HasGain(b.Type) ? FormattableString.Invariant($" Gain {b.Gain:0.0} dB") : "";
            sb.AppendLine(FormattableString.Invariant($"Filter {i++}: {(b.On ? "ON" : "OFF")} {t} Fc {b.Freq:0} Hz{gain} Q {b.Q:0.00}"));
        }
        return sb.ToString();
    }

    public static bool HasGain(FilterType t) => t is FilterType.Peak or FilterType.LowShelf or FilterType.HighShelf;
}
