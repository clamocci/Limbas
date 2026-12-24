// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Contracts;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Macondo;

public class SourceException(string code, object? details = null) : Exception(code)
{
    public string Code { get; } = code;
    public object? Details { get; } = details;
}

/// <summary>
/// PUT /v1/projects/{slug}/source: l'elenco completo delle frasi, in una sola transazione. Con `section` l'elenco è quello di una categoria
/// sola: si toccano soltanto le unità di quella categoria (e la soglia «non più di metà» si conta lì dentro), le altre restano come sono.
/// </summary>
public class SourceImporter(LimbasDb db, TimeProvider clock)
{
    private const int MaxTextLength = 10_000;

    private const int MaxScreenLength = 300;
    private const int MaxLetters = 1_000;
    private const int MaxSectionLength = 80;
    private const int MaxRevisionLength = 200;
    private const int MaxContextLength = 500;
    private const int MaxNoteLength = 2_000;
    private const int MaxAppLength = 80;
    private const int MaxKeyLength = 300;
    private const int MaxLanguageLength = 20;
    private const int MaxKeysPerUnit = 500;
    private const int MaxItems = 200_000;

    /// <param name="core">Solo il caricamento dell'elenco delle parole lo passa: le unità con questo testo e contesto sono il nucleo (<see cref="Unit.Core"/>),
    /// tutte le altre no. Il caricamento di Macondo non lo passa e non tocca il campo.</param>
    public async Task<SourceResult> ImportAsync(Project project, SourceUpload upload, bool force, CancellationToken ct, string? section = null,
        IReadOnlySet<(string Text, string Context)>? core = null)
    {
        section = string.IsNullOrWhiteSpace(section) ? null : section.Trim();
        if (section?.Length > MaxSectionLength) throw new SourceException("invalid_payload", new[] { "section troppo lunga" });
        var incoming = Validate(upload, section);

        // Con le categorie definite non nascono categorie fantasma: si carica dentro una che esiste.
        if (section is not null)
        {
            var defined = await db.ProjectSections.AsNoTracking().Where(x => x.ProjectId == project.Id).Select(x => x.Name).ToListAsync(ct);
            if (defined.Count > 0 && !defined.Contains(section)) throw new SourceException("unknown_section", new { section });
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Un solo caricamento alla volta per progetto.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM limbas.projects WHERE \"Id\" = {project.Id} FOR UPDATE", ct);

        var all = await db.Units.Include(u => u.Keys).Where(u => u.ProjectId == project.Id).ToListAsync(ct);
        // Le parole aggiunte da una persona non sono dell'elenco: il caricamento non le spegne, non le accende e non le cambia.
        var byIdentity = all.ToDictionary(u => (u.Text, u.Context));
        var units = all.Where(u => !u.AddedByPeople).ToList();
        var incomingSet = incoming.Select(i => (i.Text, i.Context)).ToHashSet();

        // Il perimetro del caricamento: tutto il progetto, o la sola categoria. Le altre unità non si toccano.
        // Una frase spenta in un'altra categoria che il blocco porta di nuovo si riattiva spostandola qui.
        bool InScope(Unit u) => section is null || (u.Section ?? "Altro") == section || (!u.Active && incomingSet.Contains((u.Text, u.Context)));
        var scope = units.Where(InScope).ToList();
        if (section is not null)
        {
            // Una frase o una chiave che sta già in un'altra categoria non si sposta di nascosto.
            var elsewhere = units.Where(u => !InScope(u) && u.Active).ToList();
            var taken = elsewhere.Select(u => (u.Text, u.Context)).ToHashSet();
            var clash = incoming.Where(i => taken.Contains((i.Text, i.Context))).Select(i => i.Text).ToList();
            var takenKeys = elsewhere.SelectMany(u => u.Keys).Select(k => (k.App, k.Key)).ToHashSet();
            clash.AddRange(incoming.SelectMany(i => i.Keys).Where(k => takenKeys.Contains((k.App, k.Key))).Select(k => $"{k.App}/{k.Key}"));
            if (clash.Count > 0) throw new SourceException("invalid_payload", clash.Select(c => $"«{c}» sta già in un'altra categoria").ToList());
        }

        var activeBefore = scope.Count(u => u.Active);
        var toDeactivate = scope.Where(u => u.Active && !incomingSet.Contains((u.Text, u.Context))).ToList();
        if (!force && toDeactivate.Count * 2 > activeBefore)
            throw new SourceException("too_many_removed", new { active = activeBefore, wouldDeactivate = toDeactivate.Count });

        int added = 0, reactivated = 0, unchanged = 0;

        // 1) Si liberano le chiavi: quelle delle unità spente e quelle che cambiano unità.
        var wantedKeys = new Dictionary<(string App, string Key), (string Text, string Context)>();
        foreach (var i in incoming)
            foreach (var k in i.Keys) wantedKeys[(k.App, k.Key)] = (i.Text, i.Context);

        foreach (var u in toDeactivate) { u.Active = false; if (core is not null) u.Core = false; }
        foreach (var u in units.Where(u => InScope(u) || !u.Active))       // le chiavi delle unità spente si liberano ovunque
        {
            var stale = u.Keys.Where(k => !u.Active
                || !wantedKeys.TryGetValue((k.App, k.Key), out var owner) || owner != (u.Text, u.Context)).ToList();
            foreach (var k in stale) db.UnitKeys.Remove(k);
        }
        await db.SaveChangesAsync(ct);   // le eliminazioni prima delle aggiunte: l'unicità delle chiavi

        // 2) Unità nuove, riattivate o invariate, con le loro chiavi.
        foreach (var i in incoming)
        {
            if (byIdentity.TryGetValue((i.Text, i.Context), out var mine) && mine.AddedByPeople) { unchanged++; continue; }
            if (!byIdentity.TryGetValue((i.Text, i.Context), out var unit))
            {
                unit = new Unit { Id = Guid.NewGuid(), ProjectId = project.Id, Text = i.Text, Context = i.Context, Active = true };
                db.Units.Add(unit);
                byIdentity[(i.Text, i.Context)] = unit;
                units.Add(unit);
                added++;
            }
            else if (!unit.Active) { unit.Active = true; reactivated++; }
            else unchanged++;

            unit.Section = section ?? i.Section;
            unit.Note = i.Note;
            unit.Screen = i.Screen;
            unit.MaxLength = i.MaxLength;
            unit.Priority = i.Priority;
            if (core is not null) unit.Core = core.Contains((i.Text, i.Context));
            var have = unit.Keys.Select(k => (k.App, k.Key)).ToHashSet();
            foreach (var k in i.Keys.Where(k => !have.Contains((k.App, k.Key))))
                db.UnitKeys.Add(new UnitKey { Id = Guid.NewGuid(), UnitId = unit.Id, ProjectId = project.Id, App = k.App, Key = k.Key });
        }
        // La revisione è quella del catalogo intero: solo il caricamento completo la cambia, non quello di una categoria.
        if (section is null)
        {
            var p = await db.Projects.SingleAsync(x => x.Id == project.Id, ct);
            p.SourceRevision = upload.SourceRevision;
        }
        await db.SaveChangesAsync(ct);

        // 3) Traduzioni già presenti in Macondo: entrano in attesa, mai riviste.
        var (imported, skipped) = await ImportExistingAsync(project, upload.Existing ?? [], section is null ? units : units.Where(InScope).ToList(), ct);

        await tx.CommitAsync(ct);
        return new SourceResult(added, reactivated, toDeactivate.Count, unchanged, imported, skipped);
    }

    private async Task<(int Imported, int Skipped)> ImportExistingAsync(
        Project project, List<ExistingTranslation> existing, List<Unit> units, CancellationToken ct)
    {
        var byKey = units.Where(u => u.Active).SelectMany(u => u.Keys.Select(k => (Key: (k.App, k.Key), Unit: u)))
            .ToDictionary(x => x.Key, x => x.Unit);
        var languages = (await db.Languages.AsNoTracking().ToListAsync(ct)).Where(l => l.ListedIn(project)).Select(l => l.Code).ToHashSet();
        var unitIds = units.Select(u => u.Id).ToList();
        var known = (await db.Proposals.Where(x => unitIds.Contains(x.UnitId))
            .Select(x => new { x.UnitId, x.LanguageCode, x.Text }).ToListAsync(ct))
            .Select(x => (x.UnitId, x.LanguageCode, x.Text)).ToHashSet();

        int imported = 0, skipped = 0;
        var now = clock.GetUtcNow();
        foreach (var e in existing)
        {
            if (!byKey.TryGetValue((e.App, e.Key), out var unit) || !languages.Contains(e.Language)) { skipped++; continue; }
            var check = TextRules.Check(unit.Text, e.Text ?? "");
            if (!check.Ok || check.Normalized == TextRules.Normalize(unit.Text)) { skipped++; continue; }
            if (!known.Add((unit.Id, e.Language, check.Normalized))) { skipped++; continue; }   // già presente

            var proposal = new Proposal
            {
                Id = Guid.NewGuid(), UnitId = unit.Id, LanguageCode = e.Language, Text = check.Normalized,
                Origin = ProposalOrigin.Import, Status = ProposalStatus.Pending, CreatedAt = now,
            };
            db.Proposals.Add(proposal);
            db.ProposalEvents.Add(new ProposalEvent
            {
                Id = Guid.NewGuid(), ProposalId = proposal.Id, FromStatus = null, ToStatus = ProposalStatus.Pending, At = now,
            });
            imported++;
        }
        await db.SaveChangesAsync(ct);
        return (imported, skipped);
    }

    private record Incoming(string Text, string Context, string? Section, string? Note, int Priority, List<SourceKey> Keys, string? Screen, int? MaxLength);

    private static List<Incoming> Validate(SourceUpload upload, string? section)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(upload.SourceRevision)) problems.Add("sourceRevision mancante");
        if (upload.Units is null) problems.Add("units mancante");
        if (upload.SourceRevision?.Length > MaxRevisionLength) problems.Add("sourceRevision troppo lunga");
        if (upload.Units?.Count > MaxItems) problems.Add("units: troppi elementi");
        if (upload.Existing?.Count > MaxItems) problems.Add("existing: troppi elementi");

        if (upload.Units?.Any(x => x is null) == true) problems.Add("units contiene un elemento vuoto");
        if (upload.Existing?.Any(x => x is null) == true) problems.Add("existing contiene un elemento vuoto");
        if (upload.Units?.Any(x => x?.Keys?.Any(k => k is null) == true) == true) problems.Add("keys contiene un elemento vuoto");
        if (problems.Count > 0) throw new SourceException("invalid_payload", problems);

        for (var n = 0; n < (upload.Existing?.Count ?? 0); n++)
        {
            var e = upload.Existing![n];
            if (e.App?.Length > MaxAppLength || e.Key?.Length > MaxKeyLength || e.Language?.Length > MaxLanguageLength || e.Text?.Length > MaxTextLength)
                problems.Add($"existing[{n}]: campo troppo lungo");
        }

        var result = new List<Incoming>();
        var identities = new HashSet<(string, string)>();
        var keys = new HashSet<(string, string)>();
        for (var n = 0; n < (upload.Units?.Count ?? 0); n++)
        {
            var u = upload.Units![n];
            var text = TextRules.Normalize(u.Text ?? "");
            var context = TextRules.Normalize(u.Context ?? "");
            if (string.IsNullOrWhiteSpace(text)) { problems.Add($"units[{n}]: testo vuoto"); continue; }
            if (text.Length > MaxTextLength) { problems.Add($"units[{n}]: testo troppo lungo"); continue; }
            if (context.Length > MaxContextLength) { problems.Add($"units[{n}]: context troppo lungo"); continue; }
            if (u.Note?.Length > MaxNoteLength) problems.Add($"units[{n}]: note troppo lunga");
            if (u.Keys?.Count > MaxKeysPerUnit) { problems.Add($"units[{n}]: troppe chiavi"); continue; }
            if (!identities.Add((text, context))) problems.Add($"units[{n}]: testo e contesto doppi");
            var unitSection = string.IsNullOrWhiteSpace(u.Section) ? null : u.Section.Trim();
            if (unitSection?.Length > MaxSectionLength) problems.Add($"units[{n}]: section troppo lunga");
            if (section is not null && unitSection is not null && unitSection != section) problems.Add($"units[{n}]: la categoria è {unitSection}, non {section}");
            var screen = string.IsNullOrWhiteSpace(u.Screen) ? null : u.Screen.Trim();
            if (screen?.Length > MaxScreenLength) problems.Add($"units[{n}]: screen troppo lungo");
            if (u.MaxLength is < 1 or > MaxLetters) problems.Add($"units[{n}]: maxLength fuori misura");
            var unitKeys = new List<SourceKey>();
            foreach (var k in u.Keys ?? [])
            {
                if (string.IsNullOrWhiteSpace(k.App) || string.IsNullOrWhiteSpace(k.Key)) { problems.Add($"units[{n}]: chiave vuota"); continue; }
                if (k.App.Length > MaxAppLength || k.Key.Length > MaxKeyLength) { problems.Add($"units[{n}]: chiave troppo lunga"); continue; }
                if (!keys.Add((k.App, k.Key))) problems.Add($"units[{n}]: chiave doppia {k.App}/{k.Key}");
                unitKeys.Add(k);
            }
            result.Add(new Incoming(text, context, section ?? unitSection, u.Note, u.Priority, unitKeys, screen, u.MaxLength));
        }
        if (problems.Count > 0) throw new SourceException("invalid_payload", problems);
        return result;
    }
}
