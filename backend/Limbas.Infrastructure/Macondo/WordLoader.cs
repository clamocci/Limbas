// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using Limbas.Contracts;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Macondo;

/// <summary>
/// Carica l'elenco dei lemmi (data/archivio/lemmi-3000.tsv) nel progetto «archivio» con lo stesso importatore di Macondo.
/// Unità: testo = lemma, contesto = categoria, sezione = categoria al plurale, priorità decrescente dalla posizione.
/// </summary>
public class WordLoader(LimbasDb db, SourceImporter importer)
{
    public const string ProjectSlug = "archivio";

    /// <summary>Plurale leggibile della categoria: «nome m» e «nome f» stanno insieme in «Nomi».</summary>
    public static string SectionOf(string category) => category.Trim().ToLowerInvariant() switch
    {
        "nome m" or "nome f" or "nome" => "Nomi",
        "verbo" => "Verbi",
        "aggettivo" => "Aggettivi",
        "avverbio" => "Avverbi",
        "pronome" => "Pronomi",
        "determinante" => "Determinanti",
        "preposizione" => "Preposizioni",
        "congiunzione" => "Congiunzioni",
        "interiezione" => "Interiezioni",
        "altro" => "Altro",
        var c => throw new SourceException("invalid_payload", new[] { $"categoria sconosciuta: {c}" }),
    };

    public static SourceUpload Parse(string[] lines)
    {
        // Prima riga = intestazione: posizione, lemma, categoria, ...
        var rows = lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Split('\t')).ToList();
        var units = new List<SourceUnit>();
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Length < 3 || string.IsNullOrWhiteSpace(r[1]) || string.IsNullOrWhiteSpace(r[2]))
                throw new SourceException("invalid_payload", new[] { $"riga {i + 2}: lemma o categoria mancante" });
            // Le parole con nota «volgare» si caricano come le altre ma in fondo: priorità sotto lo zero, sotto ogni altra (che parte da 1).
            var volgare = r.Length > 4 && r[4].Trim().Equals("volgare", StringComparison.OrdinalIgnoreCase);
            units.Add(new SourceUnit(r[1].Trim(), r[2].Trim(), SectionOf(r[2]), null, volgare ? -i : rows.Count - i, []));
        }
        // La revisione cambia solo se cambia l'elenco.
        var revision = "lemmi-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)))).ToLowerInvariant()[..12];
        return new SourceUpload(revision, units, []);
    }

    public async Task<SourceResult> LoadAsync(string path, CancellationToken ct = default)
    {
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Slug == ProjectSlug, ct)
            ?? throw new InvalidOperationException($"Progetto '{ProjectSlug}' inesistente.");
        var upload = Parse(await File.ReadAllLinesAsync(path, Encoding.UTF8, ct));
        return await importer.ImportAsync(project, upload, force: false, ct);
    }
}
