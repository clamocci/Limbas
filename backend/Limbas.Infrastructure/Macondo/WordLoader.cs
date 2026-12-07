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

    private const string ReservedHeader = "lemma\tcategoria\tforma\tpagina";
    private const string WikimediaHeader = "lemma\tcategoria\tforma\tpagina\tfonte\tindirizzo";

    /// <summary>Gli unici siti da cui si accetta una forma come CC BY-SA 4.0.</summary>
    private static readonly string[] WikimediaHosts = ["ca.wiktionary.org", "en.wiktionary.org", "incubator.wikimedia.org"];

    public record FormsResult(int Added, int AlreadyThere, int Skipped);

    private record FormRow(string Lemma, string Category, string Form, string? Source, string? Url);

    /// <summary>
    /// Due formati, riconosciuti dall'intestazione. Sei colonne (fonte e indirizzo della voce): Wikimedia, CC BY-SA 4.0.
    /// Quattro colonne (pagina del volume): lo standard del sassarese, di proprietà riservata.
    /// Un file che non dice da dove viene ogni riga si rifiuta per intero: mai una licenza indovinata.
    /// </summary>
    private static (string License, List<FormRow> Rows) ParseForms(string[] lines, string language)
    {
        SourceException Invalid(string why) => new("invalid_payload", new[] { why });
        var header = lines.Length > 0 ? lines[0] : "";
        if (header != ReservedHeader && header != WikimediaHeader) throw Invalid("intestazione attesa: lemma, categoria, forma, pagina [, fonte, indirizzo]");
        var free = header == WikimediaHeader;
        if (!free && language != "sdc") throw Invalid("il formato a quattro colonne è solo lo standard del sassarese");

        var rows = new List<FormRow>();
        foreach (var (line, n) in lines.Select((l, i) => (l, i + 1)).Skip(1).Where(x => !string.IsNullOrWhiteSpace(x.l)))
        {
            var c = line.Split('\t');
            if (c.Length != (free ? 6 : 4)) throw Invalid($"riga {n}: numero di colonne sbagliato");
            if (!free)
            {
                if (!int.TryParse(c[3], out var page)) throw Invalid($"riga {n}: manca la pagina del volume");
                rows.Add(new(c[0], c[1], c[2], $"standard ortografico del sassarese, pagina {page}", null));
                continue;
            }
            if (c[5].Contains(FormLicenses.UnauthorizedHost, StringComparison.OrdinalIgnoreCase))
                throw Invalid($"riga {n}: il Wikizionario italiano non è una fonte ammessa (vedi verifica-licenze.md)");
            var names = c[4].Split(Credit.Separator);
            var urls = c[5].Split(Credit.Separator);
            if (names.Length != urls.Length || !names.All(x => x.StartsWith("Wikizionario ", StringComparison.Ordinal)))
                throw Invalid($"riga {n}: fonte mancante o non abbinata all'indirizzo");
            if (!urls.All(x => Uri.TryCreate(x, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && WikimediaHosts.Contains(u.Host)))
                throw Invalid($"riga {n}: l'indirizzo non è una voce Wikimedia");
            if (c[4].Length > 1000 || c[5].Length > 1000) throw Invalid($"riga {n}: fonte troppo lunga");
            rows.Add(new(c[0], c[1], c[2], c[4], c[5]));
        }
        return (free ? FormLicenses.CcBySa : FormLicenses.Reserved, rows);
    }

    /// <summary>
    /// Carica forme già note da una fonte scritta: entrano approvate, senza autore, sulle parole già presenti
    /// nell'archivio, ciascuna con fonte e licenza. Non crea parole nuove (il caricamento dei lemmi le spegnerebbe).
    /// Una forma già vista, in qualunque stato, non si ripete: ciò che un curatore ha respinto non torna.
    /// Con <paramref name="allowReserved"/> falso (produzione senza permesso) un volume riservato non si carica.
    /// </summary>
    public async Task<FormsResult> LoadFormsAsync(string path, string language, bool allowReserved = true, CancellationToken ct = default)
    {
        if (!File.Exists(path)) throw new SourceException("file_not_found", path);
        var (license, rows) = ParseForms(await File.ReadAllLinesAsync(path, Encoding.UTF8, ct), language);
        if (license == FormLicenses.Reserved && !allowReserved)
            throw new SourceException("reserved_not_allowed", new[] { "forme di proprietà riservata: vedi deploy/PRODUZIONE.md" });
        if (!await db.Languages.AnyAsync(l => l.Code == language, ct)) throw new SourceException("unknown_language", language);
        var project = await db.Projects.SingleAsync(p => p.Slug == ProjectSlug, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var units = await db.Units.Where(u => u.ProjectId == project.Id && u.Active).ToDictionaryAsync(u => (u.Text, u.Context), ct);
        var existing = await db.Proposals
            .Where(x => x.LanguageCode == language && db.Units.Any(u => u.Id == x.UnitId && u.ProjectId == project.Id))
            .ToListAsync(ct);
        // Una forma non autorizzata, esclusa dalla pubblicazione, non impedisce di caricare la stessa grafia da una fonte libera.
        var known = existing.Where(x => !(license == FormLicenses.CcBySa && x.Status == ProposalStatus.Removed
                && (x.License == FormLicenses.Reserved || x.SourceUrl?.Contains(FormLicenses.UnauthorizedHost) == true)))
            .Select(x => (x.UnitId, x.Text)).ToHashSet();
        var imported = existing.Where(x => license == FormLicenses.Reserved && x.Origin == ProposalOrigin.Import && x.Source == null)
            .ToLookup(x => (x.UnitId, x.Text));

        int added = 0, there = 0, skipped = 0;
        var now = DateTimeOffset.UtcNow;
        foreach (var row in rows)
        {
            if (!units.TryGetValue((TextRules.Normalize(row.Lemma), row.Category), out var unit)) { skipped++; continue; }
            var check = TextRules.Check(unit.Text, row.Form);
            if (!check.Ok) { skipped++; continue; }
            if (!known.Add((unit.Id, check.Normalized)))
            {
                // Le forme caricate prima di tenere la fonte la ricevono al caricamento successivo.
                foreach (var old in imported[(unit.Id, check.Normalized)]) { old.Source = row.Source; old.License = license; }
                there++;
                continue;
            }

            var id = Guid.NewGuid();
            db.Proposals.Add(new Proposal
            {
                Id = id, UnitId = unit.Id, LanguageCode = language, Text = check.Normalized, Origin = ProposalOrigin.Import,
                Status = ProposalStatus.Approved, CreatedAt = now, DecidedAt = now, IsVariant = project.AllowsVariants,
                Source = row.Source, SourceUrl = row.Url, License = license,
            });
            db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = id, ToStatus = ProposalStatus.Approved, At = now });
            added++;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new FormsResult(added, there, skipped);
    }
}
