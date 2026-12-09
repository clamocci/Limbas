// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Limbas.Application;

/// <summary>
/// Un comune della Sardegna. `Language` è la lingua del comune, per tutti i 377 (data/seed/lingua-per-comune.json, derivata dalla mappa di Dch, CC BY-SA).
/// `Lat` e `Lon` sono il punto del centro abitato capoluogo (ISTAT, località puntuali 2021): serve alla mappa dell'Atlante.
/// </summary>
public record Comune(string Name, string Province, string? Language, double Lat, double Lon);

/// <summary>I comuni della Sardegna (data/seed/comuni-sardegna.tsv: ISTAT, anche via openpolis/geojson-italy, CC BY 4.0).</summary>
public static class Comuni
{
    public static readonly IReadOnlyList<Comune> All = EmbeddedTsv.Rows("comuni-sardegna.tsv")
        .Select(r => new Comune(r[2], r[3], r[4].Length == 0 ? null : r[4],
            double.Parse(r[5], CultureInfo.InvariantCulture), double.Parse(r[6], CultureInfo.InvariantCulture))).ToList();

    private static readonly Dictionary<string, Comune> ByKey = All.ToDictionary(c => Key(c.Name));

    /// <summary>Il comune con quel nome, senza badare a maiuscole, accenti, spazi ai lati e tipo di apostrofo.</summary>
    public static Comune? Find(string? name) => string.IsNullOrWhiteSpace(name) ? null : ByKey.GetValueOrDefault(Key(name));

    private static string Key(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Trim().Replace('’', '\'').Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().ToLowerInvariant();
    }
}

/// <summary>Un esempio d'uso italiano per ogni significato delle parole con più categorie (data/archivio/esempi-significati.tsv).</summary>
public static class Examples
{
    private static readonly Dictionary<(string, string), string> ByMeaning = EmbeddedTsv.Rows("esempi-significati.tsv")
        .Where(r => r[2].Length > 0).ToDictionary(r => (r[0], r[1]), r => r[2]);

    public static string? Find(string word, string category) => ByMeaning.GetValueOrDefault((word, category));
}

internal static class EmbeddedTsv
{
    /// <summary>Le righe di un file incluso nell'assembly, senza l'intestazione.</summary>
    public static IEnumerable<string[]> Rows(string name)
    {
        using var stream = typeof(EmbeddedTsv).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Manca la risorsa {name}.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var columns = reader.ReadLine()!.Split('\t').Length;
        var rows = new List<string[]>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            var cells = line.Split('\t');
            if (cells.Length != columns) throw new InvalidOperationException($"{name}: riga con {cells.Length} colonne invece di {columns}: {line}");
            rows.Add(cells);
        }
        return rows;
    }
}
