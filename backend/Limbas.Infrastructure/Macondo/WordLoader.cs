// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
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

    /// <summary>La fonte scritta da mostrare nella storia di una forma importata.</summary>
    private static string? SourceOf(string language, string page)
    {
        var name = language == "sdc" ? "standard ortografico del sassarese" : null;
        var at = int.TryParse(page, out var n) ? $"pagina {n}" : null;
        return name is null && at is null ? null : string.Join(", ", new[] { name, at }.Where(x => x != null));
    }

    public record FormsResult(int Added, int AlreadyThere, int Skipped);

    /// <summary>
    /// Carica forme già note da una fonte scritta (colonne lemma, categoria, forma): entrano approvate, senza autore,
    /// sulle parole già presenti nell'archivio. Non crea parole nuove (il caricamento dei lemmi le spegnerebbe).
    /// Una forma già vista, in qualunque stato, non si ripete: ciò che un curatore ha respinto non torna.
    /// </summary>
    public async Task<FormsResult> LoadFormsAsync(string path, string language, CancellationToken ct = default)
    {
        if (!File.Exists(path)) throw new SourceException("file_not_found", path);
        var lines = await File.ReadAllLinesAsync(path, ct);
        if (lines.Length == 0 || lines[0] != "lemma\tcategoria\tforma\tpagina")
            throw new SourceException("invalid_payload", new[] { "intestazione attesa: lemma, categoria, forma, pagina" });
        if (!await db.Languages.AnyAsync(l => l.Code == language, ct)) throw new SourceException("unknown_language", language);
        var project = await db.Projects.SingleAsync(p => p.Slug == ProjectSlug, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var units = await db.Units.Where(u => u.ProjectId == project.Id && u.Active).ToDictionaryAsync(u => (u.Text, u.Context), ct);
        var existing = await db.Proposals
            .Where(x => x.LanguageCode == language && db.Units.Any(u => u.Id == x.UnitId && u.ProjectId == project.Id))
            .ToListAsync(ct);
        var known = existing.Select(x => (x.UnitId, x.Text)).ToHashSet();
        var imported = existing.Where(x => x.Origin == ProposalOrigin.Import && x.Source == null).ToLookup(x => (x.UnitId, x.Text));

        int added = 0, there = 0, skipped = 0;
        var now = DateTimeOffset.UtcNow;
        foreach (var line in lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var cells = line.Split('\t');
            if (cells.Length < 3 || !units.TryGetValue((TextRules.Normalize(cells[0]), cells[1]), out var unit)) { skipped++; continue; }
            var check = TextRules.Check(unit.Text, cells[2]);
            if (!check.Ok) { skipped++; continue; }
            var source = SourceOf(language, cells.Length > 3 ? cells[3] : "");
            if (!known.Add((unit.Id, check.Normalized)))
            {
                // Le forme caricate prima di tenere la fonte la ricevono al caricamento successivo.
                foreach (var old in imported[(unit.Id, check.Normalized)]) old.Source = source;
                there++;
                continue;
            }

            var id = Guid.NewGuid();
            db.Proposals.Add(new Proposal
            {
                Id = id, UnitId = unit.Id, LanguageCode = language, Text = check.Normalized, Origin = ProposalOrigin.Import,
                Status = ProposalStatus.Approved, CreatedAt = now, DecidedAt = now, IsVariant = project.AllowsVariants, Source = source,
            });
            db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = id, ToStatus = ProposalStatus.Approved, At = now });
            added++;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new FormsResult(added, there, skipped);
    }
}
