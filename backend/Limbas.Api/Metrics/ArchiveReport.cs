// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Endpoints;
using Limbas.Api.Numbers;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Metrics;

/// <summary>
/// Cosa cresce nell'archivio: per ogni tipo di contenuto quanti ce ne sono (pubblicati), quanti sono nuovi nel periodo e quanti aspettano adesso.
/// Viene tutto dal database, non dalle visite, quindi c'è anche per i giorni prima che si cominciasse a contare. «Nuovi» sono le cose
/// **approvate nel periodo e mandate da persone**: i caricamenti dalle fonti non si contano. Ogni numero è un conteggio nel database, nessuna riga si carica.
/// </summary>
public static class ArchiveReport
{
    public const string Words = "words", Forms = "forms", Voices = "voices", Sayings = "sayings", Phrases = "phrases", Course = "course",
        Poems = "poems", Rhymes = "rhymes", Riddles = "riddles", Curiosities = "curiosities", Authors = "authors", Readings = "readings";
    /// <summary>L'ordine delle righe è quello della tabella della pagina.</summary>
    public static readonly string[] Types = [Words, Forms, Voices, Sayings, Phrases, Course, Poems, Rhymes, Riddles, Curiosities, Authors, Readings];

    /// <summary>`Imported`: solo per le forme, quante di quelle in tutto vengono dalle fonti; `Pending`: nullo se il tipo non ha una coda (gli autori).</summary>
    public sealed record Row(string Type, long Total, long? Imported, long New, long? Pending);
    /// <summary>Le cose nuove di un giorno in tre gruppi: forme e parole · frasi, proverbi e corso · Cultura e voci.</summary>
    public sealed record ArchiveDay(string Day, long Forms, long Phrases, long Culture);
    public sealed record LanguageForms(string Code, string Name, long Approved);
    public sealed record Result(PeriodDto Period, long NewTotal, List<Row> Rows, List<ArchiveDay> Daily, List<LanguageForms> FormsByLanguage);

    private static readonly Guid[] WordProjectIds = [PublicEndpoints.ArchiveId, WordProjects.LocalId];

    public static async Task<Result> BuildAsync(LimbasDb db, NumbersPeriod period, CancellationToken ct)
    {
        var (start, end) = (period.Start, period.End);

        // Le forme: una proposta approvata su una parola che c'è. Le proposte sono di un progetto, per via dell'unità.
        IQueryable<Proposal> Approved(params Guid[] projects) => db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Approved && db.Units.Any(u => u.Id == p.UnitId && u.Active && projects.Contains(u.ProjectId)));
        IQueryable<Proposal> Waiting(params Guid[] projects) => db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Pending && db.Units.Any(u => u.Id == p.UnitId && u.Active && projects.Contains(u.ProjectId)));
        IQueryable<Proposal> New(IQueryable<Proposal> approved) => approved.Where(p => p.Origin == ProposalOrigin.User && p.DecidedAt >= start && p.DecidedAt < end);
        async Task<Row> Project(string type, params Guid[] projects)
        {
            var all = Approved(projects);
            return new Row(type, await all.CountAsync(ct), type == Forms ? await all.CountAsync(p => p.Origin == ProposalOrigin.Import, ct) : null,
                await New(all).CountAsync(ct), await Waiting(projects).CountAsync(ct));
        }

        // Le parole italiane aggiunte da persone: nuove nel giorno della prima forma approvata (prima non esistono per il pubblico).
        var wordsAdded = await db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Approved && p.Origin == ProposalOrigin.User && p.DecidedAt != null
                        && db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == PublicEndpoints.ArchiveId && u.AddedByPeople && u.Active))
            .GroupBy(p => p.UnitId).Select(g => g.Min(p => p.DecidedAt!.Value)).Where(at => at >= start && at < end).ToListAsync(ct);
        var wordsRow = new Row(Words, await db.Units.AsNoTracking().CountAsync(u => u.ProjectId == PublicEndpoints.ArchiveId && u.Active, ct), null, wordsAdded.Count,
            await db.Proposals.AsNoTracking().Where(p => p.Status == ProposalStatus.Pending
                && db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == PublicEndpoints.ArchiveId && u.AddedByPeople && !u.Active)).Select(p => p.UnitId).Distinct().CountAsync(ct));

        var recordings = db.Recordings.AsNoTracking();
        var readings = db.CultureReadings.AsNoTracking();
        // Cultura: pubblicato = approvato e acceso; nuovo = mandato da una persona e approvato nel periodo.
        IQueryable<CultureItem> Culture(string section) => db.CultureItems.AsNoTracking().Where(i => CultureSections.KindsOf(section)!.Contains(i.Kind));
        async Task<Row> CultureRow(string type, string section)
        {
            var items = Culture(section);
            return new Row(type, await items.CountAsync(i => i.Active && i.Status == CultureStatus.Approved, ct), null,
                await items.CountAsync(i => i.Active && i.Status == CultureStatus.Approved && i.SubmittedBy != null && i.DecidedAt >= start && i.DecidedAt < end, ct),
                await items.CountAsync(i => i.Status == CultureStatus.Pending, ct));
        }
        var visibleAuthors = db.CultureAuthors.AsNoTracking().Where(a => db.CultureItems.Any(i => i.AuthorId == a.Id && i.Active && i.Status == CultureStatus.Approved));
        var newAuthors = await visibleAuthors.Where(a => a.CreatedAt >= start && a.CreatedAt < end
            && db.CultureItems.Any(i => i.AuthorId == a.Id && i.Active && i.Status == CultureStatus.Approved && i.SubmittedBy != null)).Select(a => a.CreatedAt).ToListAsync(ct);

        var rows = new List<Row>
        {
            wordsRow, await Project(Forms, WordProjectIds),
            new(Voices, await recordings.CountAsync(r => r.Status == RecordingStatus.Approved, ct), null,
                await recordings.CountAsync(r => r.Status == RecordingStatus.Approved && r.DecidedAt >= start && r.DecidedAt < end, ct),
                await recordings.CountAsync(r => r.Status == RecordingStatus.Pending, ct)),
            await Project(Sayings, PhraseProjects.SayingsId), await Project(Phrases, PhraseProjects.DailyId), await Project(Course, CourseProject.Id),
            await CultureRow(Poems, CultureSections.Poems), await CultureRow(Rhymes, CultureSections.Rhymes), await CultureRow(Riddles, CultureSections.Riddles),
            await CultureRow(Curiosities, CultureSections.Curiosities),
            new(Authors, await visibleAuthors.CountAsync(ct), null, newAuthors.Count, null),
            new(Readings, await readings.CountAsync(r => r.Status == RecordingStatus.Approved, ct), null,
                await readings.CountAsync(r => r.Status == RecordingStatus.Approved && r.DecidedAt >= start && r.DecidedAt < end, ct),
                await readings.CountAsync(r => r.Status == RecordingStatus.Pending, ct)),
        };

        // Per giorno: le stesse cose nuove, in tre gruppi (i giorni sono quelli di Roma).
        var formsByDay = await DayCounts.ByDayAsync(New(Approved(WordProjectIds)).Select(p => p.DecidedAt!.Value), Rome.DayOf, ct);
        var phrasesByDay = await DayCounts.ByDayAsync(New(Approved(PhraseProjects.SayingsId, PhraseProjects.DailyId, CourseProject.Id)).Select(p => p.DecidedAt!.Value), Rome.DayOf, ct);
        var cultureByDay = await DayCounts.ByDayAsync(db.CultureItems.AsNoTracking()
            .Where(i => i.Active && i.Status == CultureStatus.Approved && i.SubmittedBy != null && i.DecidedAt >= start && i.DecidedAt < end).Select(i => i.DecidedAt!.Value), Rome.DayOf, ct);
        var voicesByDay = await DayCounts.ByDayAsync(recordings.Where(r => r.Status == RecordingStatus.Approved && r.DecidedAt >= start && r.DecidedAt < end).Select(r => r.DecidedAt!.Value), Rome.DayOf, ct);
        var readingsByDay = await DayCounts.ByDayAsync(readings.Where(r => r.Status == RecordingStatus.Approved && r.DecidedAt >= start && r.DecidedAt < end).Select(r => r.DecidedAt!.Value), Rome.DayOf, ct);
        var daily = new List<ArchiveDay>();
        for (var d = period.From; d <= period.To; d = d.AddDays(1))
            daily.Add(new ArchiveDay(PeriodDto.Day(d),
                formsByDay.GetValueOrDefault(d) + wordsAdded.Count(at => Rome.DayOf(at) == d),
                phrasesByDay.GetValueOrDefault(d),
                cultureByDay.GetValueOrDefault(d) + voicesByDay.GetValueOrDefault(d) + readingsByDay.GetValueOrDefault(d) + newAuthors.Count(at => Rome.DayOf(at) == d)));

        // Per lingua: solo le forme approvate nel periodo (non i rifiuti), una riga per ogni lingua che c'è.
        var byLanguage = await New(Approved(WordProjectIds)).GroupBy(p => p.LanguageCode).Select(g => new { Code = g.Key, Count = g.LongCount() }).ToDictionaryAsync(x => x.Code, x => x.Count, ct);
        var languages = (await db.Languages.AsNoTracking().OrderBy(l => l.Name).ToListAsync(ct))
            .Select(l => new LanguageForms(l.Code, l.Name, byLanguage.GetValueOrDefault(l.Code)))
            .OrderByDescending(l => l.Approved).ThenBy(l => l.Name, StringComparer.CurrentCulture).ToList();

        return new Result(PeriodDto.Of(period), rows.Sum(r => r.New), rows, daily, languages);
    }
}
