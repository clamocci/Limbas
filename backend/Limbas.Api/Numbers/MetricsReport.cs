// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Numbers;

/// <summary>
/// `GET /v1/admin/metrics` (fase 0): solo ciò che il database sa già, senza tracciare nessuno. Totali, confronto con il periodo di pari durata prima,
/// serie per giorno (giorni di Roma). Nessun nome e nessun id di persona.
/// </summary>
public static class MetricsReport
{
    public const int PendingLateDays = 7;
    public const int SkippedTop = 10;
    /// <summary>Una parola saltata da una persona sola non si elenca: non dice niente di più del totale.</summary>
    public const int SkippedMinPeople = 2;

    public sealed record LanguageRow(string Code, string Name, int Curators, long Decisions, long? MedianSeconds, long? P90Seconds,
        long Pending, DateTimeOffset? OldestPendingAt, long PendingOverSevenDays, DateTimeOffset? OldestOverSevenDaysAt);
    public sealed record Queue(long Pending, DateTimeOffset? OldestPendingAt, long PendingOverSevenDays, DateTimeOffset? OldestOverSevenDaysAt);
    public sealed record Submissions(Counted Total, List<TypeCount> ByType);
    public sealed record Approvals(Counted Total, Counted Corrected, Counted Rejected, List<TypeCount> ByType);
    public sealed record ReviewTime(Measure Median, Measure P90);
    public sealed record Contributors(Counted Active, Counted New);
    public sealed record Voices(Counted Submitted, Counted Approved, Counted Rejected, Counted ApprovedSeconds);
    public sealed record Reports(Counted Opened, Counted Closed, Counted ClosedKept, Counted ClosedRemoved, long OpenNow, Measure MedianCloseSeconds);
    public sealed record SkippedWord(string Text, string Language, string LanguageName, long People);
    public sealed record Skipped(Counted Total, List<SkippedWord> Top);
    public sealed record DayRow(string Day, long Registrations, long Confirmations, long Submissions, long Approvals, long Rejections);
    /// <summary>Le proposte in attesa alla fine di un giorno (ricostruite da invio e decisione).</summary>
    public sealed record QueuePoint(string Day, long Pending);
    public sealed record Accounts(long Total);
    public sealed record LanguageWithout(string Code, string Name, long Pending);
    /// <summary>Solo numeri aggregati: chi cura più lingue si conta una volta sola, e non c'è nessun nome.</summary>
    public sealed record CuratorStats(long Total, long Active, long New, long OpenInvitations, long LanguagesCovered, long LanguagesTotal, List<LanguageWithout> WithoutCurator);
    public sealed record Result(PeriodDto Period, DateTimeOffset GeneratedAt, Counted Registrations, Counted Confirmations, Submissions Submissions,
        Approvals Decisions, ReviewTime ReviewTime, Queue Queue, List<LanguageRow> Languages, Contributors Contributors, Voices Voices, Reports Reports,
        Skipped SkippedWords, List<DayRow> Daily, List<QueuePoint> QueueHistory, Accounts Users, CuratorStats Curators);

    /// <param name="perPersonStats">Con le statistiche per persona spente, il tempo di decisione di una lingua con un solo curatore non esce: sarebbe il ritmo di una persona.</param>
    public static async Task<Result> BuildAsync(LimbasDb db, NumbersPeriod period, TimeProvider clock, CancellationToken ct, bool perPersonStats = true)
    {
        var now = clock.GetUtcNow();
        var (since, end) = (period.PreviousStart, period.End);
        Counted Count(IEnumerable<DateTimeOffset> at)
        {
            long cur = 0, prev = 0;
            foreach (var a in at) { if (period.Contains(a)) cur++; else if (period.ContainsPrevious(a)) prev++; }
            return new Counted(cur, prev);
        }

        // Iscrizioni e conferme: le registrazioni mai confermate si cancellano dopo 24 ore, quindi si contano i sopravvissuti.
        var created = await db.Users.AsNoTracking().Where(u => u.CreatedAt >= since && u.CreatedAt < end).Select(u => u.CreatedAt).ToListAsync(ct);
        var confirmed = await db.Users.AsNoTracking().Where(u => u.EmailConfirmedAt >= since && u.EmailConfirmedAt < end).Select(u => u.EmailConfirmedAt!.Value).ToListAsync(ct);

        // Invii: contributi di persone (non i caricamenti dalle fonti, non le correzioni dei curatori).
        var proposals = await (from p in db.Proposals.AsNoTracking()
                               join u in db.Units.AsNoTracking() on p.UnitId equals u.Id
                               where p.Origin == ProposalOrigin.User && p.OriginalProposalId == null && p.CreatedAt >= since && p.CreatedAt < end
                               select new { p.CreatedAt, p.AuthorId, u.ProjectId }).ToListAsync(ct);
        var culture = await db.CultureItems.AsNoTracking().Where(i => i.SubmittedAt >= since && i.SubmittedAt < end)
            .Select(i => new { At = i.SubmittedAt!.Value, i.SubmittedBy }).ToListAsync(ct);
        string TypeOf(Guid project) => project == PhraseProjects.SayingsId || project == PhraseProjects.DailyId ? DecisionTypes.Phrases
            : project == CourseProject.Id ? DecisionTypes.Course : DecisionTypes.Words;
        var submitted = proposals.Select(p => (At: p.CreatedAt, Type: TypeOf(p.ProjectId))).Concat(culture.Select(c => (c.At, Type: DecisionTypes.Culture))).ToList();
        List<TypeCount> ByType(IEnumerable<(DateTimeOffset At, string Type)> rows)
        {
            var list = rows.ToList();
            return DecisionTypes.All.Select(t => new TypeCount(t, list.Count(r => r.Type == t && period.Contains(r.At)), list.Count(r => r.Type == t && period.ContainsPrevious(r.At)))).ToList();
        }

        // Decisioni (regola unica) e tempi di revisione.
        var loaded = await StaffDecisions.LoadAsync(db, since, end, null, ct);
        var decisions = loaded.Decisions;
        var now_ = decisions.Where(d => period.Contains(d.At)).ToList();
        var before = decisions.Where(d => period.ContainsPrevious(d.At)).ToList();
        var approvals = decisions.Where(d => d.IsApproval).ToList();
        var rejections = decisions.Where(d => d.Outcome == DecisionOutcomes.Rejected).ToList();
        var ageNow = Stats.MedianAndP90(now_.Where(d => d.AgeSeconds != null).Select(d => d.AgeSeconds!.Value));
        var agePrev = Stats.MedianAndP90(before.Where(d => d.AgeSeconds != null).Select(d => d.AgeSeconds!.Value));

        // La coda adesso (la stessa che vedono i curatori); non dipende dal periodo.
        var late = now.AddDays(-PendingLateDays);
        var pendingRows = await db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Pending && db.Units.Any(u => u.Id == p.UnitId && (u.Active || u.AddedByPeople)))
            .Select(p => new { p.LanguageCode, p.CreatedAt }).ToListAsync(ct);
        var curatorRows = await (from c in db.Curators.AsNoTracking() join u in db.Users.AsNoTracking() on c.UserId equals u.Id
                                 where !u.IsSuspended select c.LanguageCode).ToListAsync(ct);
        var languages = await db.Languages.AsNoTracking().OrderBy(l => l.Name).ToListAsync(ct);
        Queue QueueOf(IEnumerable<DateTimeOffset> created)
        {
            var list = created.ToList();
            var over = list.Where(c => c < late).ToList();
            return new Queue(list.Count, list.Count == 0 ? null : list.Min(), over.Count, over.Count == 0 ? null : over.Min());
        }
        var langRows = new List<LanguageRow>();
        foreach (var l in languages)
        {
            var q = QueueOf(pendingRows.Where(p => p.LanguageCode == l.Code).Select(p => p.CreatedAt));
            var curators = curatorRows.Count(c => c == l.Code);
            var mine = now_.Where(d => d.Language == l.Code).ToList();
            if (curators == 0 && q.Pending == 0 && mine.Count == 0) continue;
            var (median, p90) = Stats.MedianAndP90(mine.Where(d => d.AgeSeconds != null).Select(d => d.AgeSeconds!.Value));
            if (!perPersonStats && curators == 1) (median, p90) = (null, null);
            langRows.Add(new LanguageRow(l.Code, l.Name, curators, mine.Count, median, p90, q.Pending, q.OldestPendingAt, q.PendingOverSevenDays, q.OldestOverSevenDaysAt));
        }

        // Contributori: chi ha mandato almeno un contributo (proposte, voci, Cultura); nuovo = il primo di sempre cade nel periodo.
        var voiceRows = await db.Recordings.AsNoTracking().Where(r => r.CreatedAt >= since && r.CreatedAt < end).Select(r => new { r.CreatedAt, r.AuthorId }).ToListAsync(ct);
        var contributions = proposals.Where(p => p.AuthorId != null).Select(p => (Author: p.AuthorId!.Value, At: p.CreatedAt))
            .Concat(voiceRows.Where(v => v.AuthorId != null).Select(v => (Author: v.AuthorId!.Value, At: v.CreatedAt)))
            .Concat(culture.Where(c => c.SubmittedBy != null).Select(c => (Author: c.SubmittedBy!.Value, At: c.At))).ToList();
        var firsts = await FirstContributionsAsync(db, ct);
        Contributors ContribOf()
        {
            HashSet<Guid> Active(Func<DateTimeOffset, bool> f) => contributions.Where(c => f(c.At)).Select(c => c.Author).ToHashSet();
            var (a, pa) = (Active(period.Contains), Active(period.ContainsPrevious));
            return new Contributors(new Counted(a.Count, pa.Count),
                new Counted(a.Count(x => firsts.TryGetValue(x, out var f) && period.Contains(f)), pa.Count(x => firsts.TryGetValue(x, out var f) && period.ContainsPrevious(f))));
        }

        // Voci.
        var decidedVoices = await db.Recordings.AsNoTracking().Where(r => r.DecidedAt >= since && r.DecidedAt < end && (r.Status == RecordingStatus.Approved || r.Status == RecordingStatus.Rejected))
            .Select(r => new { At = r.DecidedAt!.Value, r.Status, r.DurationMs }).ToListAsync(ct);
        var approvedVoices = decidedVoices.Where(v => v.Status == RecordingStatus.Approved).ToList();
        long Seconds(Func<DateTimeOffset, bool> f) => (long)Math.Round(approvedVoices.Where(v => f(v.At)).Sum(v => v.DurationMs) / 1000.0);

        // Segnalazioni (parole e Cultura).
        var reportRows = await db.Reports.AsNoTracking().Where(r => r.CreatedAt >= since && r.CreatedAt < end || r.ClosedAt >= since && r.ClosedAt < end)
            .Select(r => new { r.CreatedAt, r.ClosedAt, r.Outcome }).ToListAsync(ct);
        var cultureReports = await db.CultureReports.AsNoTracking().Where(r => r.CreatedAt >= since && r.CreatedAt < end || r.ClosedAt >= since && r.ClosedAt < end)
            .Select(r => new { r.CreatedAt, r.ClosedAt, r.Outcome }).ToListAsync(ct);
        var allReports = reportRows.Concat(cultureReports).ToList();
        var openNow = await db.Reports.CountAsync(r => r.ClosedAt == null, ct) + await db.CultureReports.CountAsync(r => r.ClosedAt == null, ct);
        var closed = allReports.Where(r => r.ClosedAt != null).ToList();
        Measure CloseTime()
        {
            long? Of(Func<DateTimeOffset, bool> f) => Stats.MedianAndP90(closed.Where(r => f(r.ClosedAt!.Value)).Select(r => (r.ClosedAt!.Value - r.CreatedAt).TotalSeconds)).Median;
            return new Measure(Of(period.Contains), Of(period.ContainsPrevious));
        }

        // Parole saltate: le righe di `skips` hanno solo l'ultimo salto di ciascuno.
        var skipRows = await db.Skips.AsNoTracking().Where(s => s.SkippedAt >= since && s.SkippedAt < end).Select(s => new { s.UnitId, s.LanguageCode, s.SkippedAt }).ToListAsync(ct);
        var topIds = skipRows.Where(s => period.Contains(s.SkippedAt)).GroupBy(s => (s.UnitId, s.LanguageCode))
            .Select(g => (g.Key.UnitId, g.Key.LanguageCode, People: g.Count())).Where(g => g.People >= SkippedMinPeople)
            .OrderByDescending(g => g.People).ThenBy(g => g.UnitId).Take(SkippedTop).ToList();
        var unitIds = topIds.Select(t => t.UnitId).ToList();
        var texts = unitIds.Count == 0 ? [] : await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Text, ct);
        var languageNames = languages.ToDictionary(l => l.Code, l => l.Name);
        var top = topIds.Select(t => new SkippedWord(texts.GetValueOrDefault(t.UnitId, ""), t.LanguageCode, languageNames.GetValueOrDefault(t.LanguageCode, t.LanguageCode), t.People)).ToList();

        // La serie per giorno.
        var daily = new List<DayRow>();
        var byDay = (IEnumerable<DateTimeOffset> at) => at.Where(period.Contains).GroupBy(Rome.DayOf).ToDictionary(g => g.Key, g => (long)g.Count());
        var (dReg, dConf, dSub) = (byDay(created), byDay(confirmed), byDay(submitted.Select(s => s.At)));
        var dApp = byDay(approvals.Select(a => a.At));
        var dRej = byDay(rejections.Select(a => a.At));
        for (var d = period.From; d <= period.To; d = d.AddDays(1))
            daily.Add(new DayRow(PeriodDto.Day(d), dReg.GetValueOrDefault(d), dConf.GetValueOrDefault(d), dSub.GetValueOrDefault(d), dApp.GetValueOrDefault(d), dRej.GetValueOrDefault(d)));

        var total = QueueOf(pendingRows.Select(p => p.CreatedAt));
        var activeDeciders = now_.Select(d => d.ActorId).ToHashSet();
        var curatorStats = await CuratorStatsAsync(db, period, now, languages, pendingRows.Select(p => p.LanguageCode).ToList(), activeDeciders, ct);
        return new Result(PeriodDto.Of(period), now, Count(created), Count(confirmed),
            new Submissions(Count(submitted.Select(s => s.At)), ByType(submitted)),
            new Approvals(Count(approvals.Select(a => a.At)), Count(approvals.Where(a => a.Outcome == DecisionOutcomes.Corrected).Select(a => a.At)),
                Count(rejections.Select(r => r.At)), ByType(approvals.Select(a => (a.At, a.Type)))),
            new ReviewTime(new Measure(ageNow.Median, agePrev.Median), new Measure(ageNow.P90, agePrev.P90)),
            total, langRows, ContribOf(),
            new Voices(Count(voiceRows.Select(v => v.CreatedAt)), Count(approvedVoices.Select(v => v.At)),
                Count(decidedVoices.Where(v => v.Status == RecordingStatus.Rejected).Select(v => v.At)), new Counted(Seconds(period.Contains), Seconds(period.ContainsPrevious))),
            new Reports(Count(allReports.Select(r => r.CreatedAt)), Count(closed.Select(r => r.ClosedAt!.Value)),
                Count(closed.Where(r => r.Outcome == "kept").Select(r => r.ClosedAt!.Value)), Count(closed.Where(r => r.Outcome == "removed").Select(r => r.ClosedAt!.Value)), openNow, CloseTime()),
            new Skipped(Count(skipRows.Select(s => s.SkippedAt)), top), daily, await QueueHistoryAsync(db, period, ct),
            new Accounts(await db.Users.AsNoTracking().CountAsync(ct)), curatorStats);
    }

    /// <summary>
    /// Le proposte che sono state in coda almeno una volta: l'uscita è la decisione o, se non c'è, il primo passaggio da «in attesa» a un altro stato
    /// (ritirata, sostituita, tolta). Le proposte nate già decise (le correzioni di una forma approvata ereditano la data della decisione) non sono mai
    /// state in coda.
    /// </summary>
    private sealed class QueueSpan { public DateTimeOffset Entered { get; init; } public DateTimeOffset? Left { get; init; } }

    private static IQueryable<QueueSpan> QueueSpans(LimbasDb db) => db.Proposals.AsNoTracking()
        .Where(p => db.Units.Any(u => u.Id == p.UnitId && (u.Active || u.AddedByPeople))
            && !(p.DecidedAt != null && p.DecidedAt < p.CreatedAt)
            && (p.Status == ProposalStatus.Pending || p.DecidedAt != null
                || db.ProposalEvents.Any(e => e.ProposalId == p.Id && e.FromStatus == ProposalStatus.Pending && e.ToStatus != ProposalStatus.Pending)))
        .Select(p => new QueueSpan
        {
            Entered = p.CreatedAt,
            Left = p.DecidedAt ?? db.ProposalEvents.Where(e => e.ProposalId == p.Id && e.FromStatus == ProposalStatus.Pending && e.ToStatus != ProposalStatus.Pending).Min(e => (DateTimeOffset?)e.At),
        });

    /// <summary>
    /// Le proposte in attesa alla fine di ogni giorno del periodo: quelle arrivate fino a quel giorno meno quelle uscite dalla coda. Il punto di partenza è
    /// contato dal database, poi si sommano i movimenti dei soli giorni del periodo.
    /// </summary>
    internal static async Task<List<QueuePoint>> QueueHistoryAsync(LimbasDb db, NumbersPeriod period, CancellationToken ct)
    {
        var (start, end) = (period.Start, period.End);
        var spans = QueueSpans(db);
        var baseline = await spans.CountAsync(x => x.Entered < start, ct) - await spans.CountAsync(x => x.Left != null && x.Left < start, ct);
        // I giorni sono quelli di Roma, raggruppati dal database: i caricamenti dalle fonti portano migliaia di righe in un giorno.
        var arrived = await DayCounts.ByDayAsync(spans.Where(x => x.Entered >= start && x.Entered < end).Select(x => x.Entered), Rome.DayOf, ct);
        var left = await DayCounts.ByDayAsync(spans.Where(x => x.Left >= start && x.Left < end).Select(x => x.Left!.Value), Rome.DayOf, ct);
        var points = new List<QueuePoint>();
        var pending = (long)baseline;
        for (var d = period.From; d <= period.To; d = d.AddDays(1))
        {
            pending += arrived.GetValueOrDefault(d) - left.GetValueOrDefault(d);
            points.Add(new QueuePoint(PeriodDto.Day(d), pending));
        }
        return points;
    }

    private static async Task<CuratorStats> CuratorStatsAsync(LimbasDb db, NumbersPeriod period, DateTimeOffset now, List<Language> languages,
        List<string> pendingLanguages, HashSet<Guid> deciders, CancellationToken ct)
    {
        // Una riga per persona e lingua: qui si conta ciascuna persona una volta sola.
        var rows = await (from c in db.Curators.AsNoTracking() join u in db.Users.AsNoTracking() on c.UserId equals u.Id
                          where !u.IsSuspended select new { c.UserId, c.LanguageCode, c.CreatedAt }).ToListAsync(ct);
        var people = rows.Select(r => r.UserId).ToHashSet();
        // «Nuovo» è chi, in tutte le sue lingue, ha cominciato nel periodo: una riga senza data o precedente lo rende un curatore di prima.
        var firsts = rows.GroupBy(r => r.UserId).Where(g => g.All(r => r.CreatedAt != null)).Select(g => g.Min(r => r.CreatedAt!.Value)).ToList();
        var covered = rows.Select(r => r.LanguageCode).ToHashSet();
        var open = await db.CuratorInvitations.AsNoTracking().CountAsync(i => i.AcceptedAt == null && i.WithdrawnAt == null && i.ExpiresAt > now, ct);
        var without = languages.Where(l => !covered.Contains(l.Code))
            .Select(l => new LanguageWithout(l.Code, l.Name, pendingLanguages.Count(c => c == l.Code))).ToList();
        return new CuratorStats(people.Count, people.Count(deciders.Contains), firsts.Count(period.Contains), open, covered.Count(c => languages.Any(l => l.Code == c)),
            languages.Count, without);
    }

    /// <summary>Il giorno del primo contributo di ciascuno (proposte, voci, Cultura), da sempre.</summary>
    private static async Task<Dictionary<Guid, DateTimeOffset>> FirstContributionsAsync(LimbasDb db, CancellationToken ct)
    {
        var a = await db.Proposals.AsNoTracking().Where(p => p.Origin == ProposalOrigin.User && p.OriginalProposalId == null && p.AuthorId != null)
            .GroupBy(p => p.AuthorId!.Value).Select(g => new { Id = g.Key, At = g.Min(p => p.CreatedAt) }).ToListAsync(ct);
        var b = await db.Recordings.AsNoTracking().Where(r => r.AuthorId != null)
            .GroupBy(r => r.AuthorId!.Value).Select(g => new { Id = g.Key, At = g.Min(r => r.CreatedAt) }).ToListAsync(ct);
        var c = await db.CultureItems.AsNoTracking().Where(i => i.SubmittedBy != null && i.SubmittedAt != null)
            .GroupBy(i => i.SubmittedBy!.Value).Select(g => new { Id = g.Key, At = g.Min(i => i.SubmittedAt!.Value) }).ToListAsync(ct);
        return a.Concat(b).Concat(c).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Min(x => x.At));
    }
}
