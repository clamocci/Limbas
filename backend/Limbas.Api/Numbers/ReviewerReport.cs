// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Endpoints;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Numbers;

/// <summary>
/// Il lavoro dei revisori (README «Numeri» §9): decisioni, non tempo. Si misurano solo le decisioni (regola unica in <see cref="StaffDecisions"/>),
/// mai le ore sul sito o quando una persona è collegata. L'elenco è in ordine alfabetico, mai per numero di decisioni.
/// </summary>
public static class ReviewerReport
{
    public const int InactiveDays = 30;
    public const int PendingPerCurator = 30;
    public const int LateDays = 7;
    public const int Weeks = 12;
    public const int ChangedItems = 20;
    public const int MinCuratorsForStaffTotal = 3;
    public const string LeftLabel = "una persona che ha lasciato lo staff";
    public const string NoNameLabel = "una persona senza nome";

    // ---- forma delle risposte --------------------------------------------------------------

    public sealed record DecisionTotals(long Total, long Approved, long Corrected, long Rejected, long PreviousTotal, double? ChangePercent,
        long? MedianAgeSeconds, long? P90AgeSeconds, long? PreviousMedianAgeSeconds);
    public sealed record Breakdown(string Key, string? Name, long Decisions, long Approved, long Corrected, long Rejected, long? MedianAgeSeconds);
    public sealed record WeekRow(string Start, long Decisions);
    public sealed record MonthRow(string Month, long Approved, long Corrected, long Rejected);
    public sealed record PersonLanguage(string Code, string Name, DateTimeOffset? Since);
    public sealed record Person(Guid UserId, string DisplayName, bool Left, bool Former, bool Suspended, List<PersonLanguage> Languages);

    public sealed record ReviewerRow(Person Person, DecisionTotals Decisions, long ActiveDays, DateTimeOffset? LastDecisionAt, long PendingInTheirLanguages, List<WeekRow> Weeks);
    public sealed record StaffSummary(Counted Decisions, long ActiveReviewers, long TotalReviewers, Measure MedianAgeSeconds, Measure P90AgeSeconds, long PendingNow, DateTimeOffset? OldestPendingAt);
    public sealed record OtherCurator(string Code, string Name, long OtherActiveCurators);
    public sealed record InactiveAttention(Guid UserId, string DisplayName, DateTimeOffset? LastDecisionAt, long? DaysSince, List<OtherCurator> Languages);
    public sealed record ActiveName(Guid UserId, string DisplayName);
    public sealed record OverloadedAttention(string Code, string Name, long Pending, long PendingOverSevenDays, DateTimeOffset? OldestPendingAt,
        long ActiveCurators, List<ActiveName> ActiveCuratorNames, bool TooMuchWork, bool OldestOverSevenDays);
    public sealed record Attention(List<InactiveAttention> Inactive, List<OverloadedAttention> Overloaded);
    public sealed record Uncovered(string Code, string Name, long Pending, DateTimeOffset? OldestPendingAt);
    public sealed record ListResult(PeriodDto Period, DateTimeOffset GeneratedAt, StaffSummary Summary, Attention Attention, List<Uncovered> LanguagesWithoutCurator,
        List<ReviewerRow> Reviewers, List<WeekRow> StaffWeeks);

    public sealed record ReportsClosed(long Total, long Kept, long Removed);
    public sealed record VoicesDecided(long Total, long Kept, long NotKept);
    public sealed record OtherWork(ReportsClosed ReportsClosed, long FormsCorrected, VoicesDecided Voices, long CourseChoices, long Annulled);
    public sealed record Care(long RejectionsWithReadyReason, long RejectionsWithWrittenReason, long SelfDecided);
    public sealed record ChangedItem(Guid ProposalId, string Language, string LanguageName, string Type, string? UnitText, string Text, DateTimeOffset ApprovedAt,
        string Change, DateTimeOffset ChangedAt, string? ChangedBy, string? Reason, string? ReportReason);
    public sealed record ChangedAfter(long Count, long Approvals, double? Percent, List<ChangedItem> Items, long More);
    public sealed record DetailResult(PeriodDto Period, DateTimeOffset GeneratedAt, Person Person, DecisionTotals Decisions, long ActiveDays, DateTimeOffset? LastDecisionAt,
        DateTimeOffset? LastActivityAt, List<MonthRow> ByMonth, List<Breakdown> ByLanguage, List<Breakdown> ByType, OtherWork Other, Care Care, ChangedAfter ChangedAfter,
        List<WeekRow> Weeks);

    /// <summary>`DecisionsByStaff` solo con almeno <see cref="MinCuratorsForStaffTotal"/> curatori: con due, sottraendo le proprie si ricaverebbero le decisioni dell'altro.</summary>
    public sealed record MyLanguage(string Code, string Name, long Pending, DateTimeOffset? OldestPendingAt, long Curators, long? DecisionsByStaff);
    public sealed record MyChange(string Language, string LanguageName, string Type, string? UnitText, string Text, DateTimeOffset ApprovedAt, string Change, DateTimeOffset ChangedAt);
    public sealed record MyChangedAfter(long Count, long Approvals, List<MyChange> Items, long More);
    public sealed record MeResult(PeriodDto Period, DateTimeOffset GeneratedAt, DecisionTotals Decisions, long ActiveDays, DateTimeOffset? LastDecisionAt,
        List<Breakdown> ByLanguage, List<WeekRow> Weeks, List<MyLanguage> Languages, MyChangedAfter ChangedAfter, long Annulled);

    // ---- aiuti comuni ------------------------------------------------------------------------

    /// <summary>
    /// Tutto il lavoro letto una volta sola, da quando esiste Limbas fino a adesso: il periodo scelto filtra i totali, ma le settimane (sempre le ultime 12),
    /// l'ultima decisione e l'ultima attività, e «Da guardare» non dipendono dal periodo, anche se è nel passato.
    /// </summary>
    private static Task<ReviewerData> LoadAsync(LimbasDb db, Guid? actor, TimeProvider clock, CancellationToken ct) =>
        ReviewerData.LoadAsync(db, Rome.StartOf(NumbersPeriod.Epoch), clock.GetUtcNow().AddDays(1), actor, ct);

    private static DecisionTotals Totals(IReadOnlyCollection<StaffDecision> all, NumbersPeriod p)
    {
        var cur = all.Where(d => p.Contains(d.At)).ToList();
        var prev = all.Where(d => p.ContainsPrevious(d.At)).ToList();
        var age = Stats.MedianAndP90(cur.Where(d => d.AgeSeconds != null).Select(d => d.AgeSeconds!.Value));
        var agePrev = Stats.MedianAndP90(prev.Where(d => d.AgeSeconds != null).Select(d => d.AgeSeconds!.Value));
        return new DecisionTotals(cur.Count, cur.Count(d => d.Outcome == DecisionOutcomes.Approved), cur.Count(d => d.Outcome == DecisionOutcomes.Corrected),
            cur.Count(d => d.Outcome == DecisionOutcomes.Rejected), prev.Count, Stats.ChangePercent(cur.Count, prev.Count), age.Median, age.P90, agePrev.Median);
    }

    private static Breakdown Break(string key, string? name, IReadOnlyCollection<StaffDecision> rows) =>
        new(key, name, rows.Count, rows.Count(d => d.Outcome == DecisionOutcomes.Approved), rows.Count(d => d.Outcome == DecisionOutcomes.Corrected),
            rows.Count(d => d.Outcome == DecisionOutcomes.Rejected), Stats.MedianAndP90(rows.Where(d => d.AgeSeconds != null).Select(d => d.AgeSeconds!.Value)).Median);

    private static List<WeekRow> WeekRows(IEnumerable<DateTimeOffset> at, TimeProvider clock)
    {
        var current = Rome.WeekStart(Rome.Today(clock));
        var counts = at.GroupBy(a => Rome.WeekStart(Rome.DayOf(a))).ToDictionary(g => g.Key, g => (long)g.Count());
        return Enumerable.Range(0, Weeks).Select(i => current.AddDays(-7 * (Weeks - 1 - i))).Select(w => new WeekRow(PeriodDto.Day(w), counts.GetValueOrDefault(w))).ToList();
    }

    private static long ActiveDays(IEnumerable<DateTimeOffset> activity, NumbersPeriod p) => activity.Where(p.Contains).Select(Rome.DayOf).Distinct().Count();

    private sealed record Account(Guid Id, string? Nickname, string Email, bool Suspended);

    private static Person PersonOf(Account u, IEnumerable<(string Code, DateTimeOffset? Since)> languages, Dictionary<string, string> names)
    {
        var left = AdminEndpoints.IsAnonymous(u.Email);
        var langs = languages.Select(l => new PersonLanguage(l.Code, names.GetValueOrDefault(l.Code, l.Code), l.Since)).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var display = left ? LeftLabel : u.Nickname ?? NoNameLabel;
        return new Person(u.Id, display, left, !left && langs.Count == 0, u.Suspended, langs);
    }

    private sealed record PendingRow(string Language, DateTimeOffset CreatedAt);

    private static async Task<List<PendingRow>> PendingAsync(LimbasDb db, CancellationToken ct) =>
        await db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Pending && db.Units.Any(u => u.Id == p.UnitId && (u.Active || u.AddedByPeople)))
            .Select(p => new PendingRow(p.LanguageCode, p.CreatedAt)).ToListAsync(ct);

    // ---- elenco ------------------------------------------------------------------------------

    public static async Task<ListResult> BuildListAsync(LimbasDb db, NumbersPeriod period, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var data = await LoadAsync(db, null, clock, ct);
        var all = data.Decisions.Decisions;
        var languages = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
        var curators = await (from c in db.Curators.AsNoTracking() join u in db.Users.AsNoTracking() on c.UserId equals u.Id
                              select new { c.UserId, c.LanguageCode, c.CreatedAt, u.Nickname, u.Email, u.IsSuspended }).ToListAsync(ct);
        var deciders = all.Where(d => period.Contains(d.At)).Select(d => d.ActorId).Distinct().ToList();
        var ids = curators.Select(c => c.UserId).Concat(deciders).Distinct().ToList();
        var accounts = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new Account(u.Id, u.Nickname, u.Email, u.IsSuspended)).ToDictionaryAsync(u => u.Id, ct);
        var pending = await PendingAsync(db, ct);
        var pendingBy = pending.GroupBy(p => p.Language).ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<ReviewerRow>();
        foreach (var id in ids.Where(accounts.ContainsKey))
        {
            var mine = all.Where(d => d.ActorId == id).ToList();
            var langs = curators.Where(c => c.UserId == id).Select(c => (c.LanguageCode, c.CreatedAt)).ToList();
            var person = PersonOf(accounts[id], langs, languages);
            var activity = data.ActivityOf(id).ToList();
            rows.Add(new ReviewerRow(person, Totals(mine, period), ActiveDays(activity, period), mine.Count == 0 ? null : mine.Max(d => d.At),
                langs.Sum(l => (long)(pendingBy.GetValueOrDefault(l.LanguageCode)?.Count ?? 0)), WeekRows(mine.Select(d => d.At), clock)));
        }
        rows = rows.OrderBy(r => r.Person.Left).ThenBy(r => r.Person.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Person.UserId).ToList();

        // «Da guardare».
        var activeSince = now.AddDays(-InactiveDays);
        var activeIds = rows.Where(r => r.LastDecisionAt >= activeSince).Select(r => r.Person.UserId).ToHashSet();
        var current = rows.Where(r => r.Person.Languages.Count > 0 && !r.Person.Suspended && !r.Person.Left).ToList();
        var inactive = new List<InactiveAttention>();
        foreach (var r in current.Where(r => !activeIds.Contains(r.Person.UserId)))
        {
            var since = r.Person.Languages.Min(l => l.Since);
            // Uno che non ha mai deciso ma è curatore da poco non è fermo: ha appena cominciato.
            if (r.LastDecisionAt is null && since is { } s && s >= activeSince) continue;
            long? days = r.LastDecisionAt is { } last ? Rome.Today(clock).DayNumber - Rome.DayOf(last).DayNumber : null;
            var others = r.Person.Languages.Select(l => new OtherCurator(l.Code, l.Name,
                current.Count(o => o.Person.UserId != r.Person.UserId && activeIds.Contains(o.Person.UserId) && o.Person.Languages.Any(x => x.Code == l.Code)))).ToList();
            inactive.Add(new InactiveAttention(r.Person.UserId, r.Person.DisplayName, r.LastDecisionAt, days, others));
        }
        var late = now.AddDays(-LateDays);
        var overloaded = new List<OverloadedAttention>();
        var uncovered = new List<Uncovered>();
        foreach (var (code, name) in languages.OrderBy(l => l.Value, StringComparer.CurrentCultureIgnoreCase))
        {
            var p = pendingBy.GetValueOrDefault(code) ?? [];
            if (p.Count == 0) continue;
            var covering = current.Where(r => r.Person.Languages.Any(l => l.Code == code)).ToList();
            var oldest = p.Min(x => x.CreatedAt);
            if (covering.Count == 0)
            {
                // Senza nessun curatore che possa decidere: nessuno, o solo persone sospese o che hanno lasciato.
                if (!curators.Any(c => c.LanguageCode == code && !c.IsSuspended && !AdminEndpoints.IsAnonymous(c.Email))) uncovered.Add(new Uncovered(code, name, p.Count, oldest));
                continue;
            }
            var active = covering.Where(r => activeIds.Contains(r.Person.UserId)).ToList();
            var perCurator = p.Count / (double)Math.Max(1, active.Count);
            var over = p.Count(x => x.CreatedAt < late);
            var tooMuch = perCurator > PendingPerCurator;
            if (tooMuch || over > 0)
                overloaded.Add(new OverloadedAttention(code, name, p.Count, over, oldest, active.Count,
                    active.Select(a => new ActiveName(a.Person.UserId, a.Person.DisplayName)).ToList(), tooMuch, over > 0));
        }
        inactive = inactive.OrderBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();

        // La coda: le lingue che hanno almeno un curatore, anche se oggi sospeso (quelle senza nessuno stanno solo in `languagesWithoutCurator`).
        var covered = languages.Keys.Where(c => curators.Any(x => x.LanguageCode == c)).ToHashSet();
        var queue = pending.Where(x => covered.Contains(x.Language)).ToList();
        var totals = Totals(all, period);
        var cur = all.Where(d => period.Contains(d.At)).ToList();
        var prev = all.Where(d => period.ContainsPrevious(d.At)).ToList();
        var summary = new StaffSummary(new Counted(cur.Count, prev.Count), current.Count(r => r.Decisions.Total > 0), current.Count,
            new Measure(totals.MedianAgeSeconds, totals.PreviousMedianAgeSeconds), new Measure(totals.P90AgeSeconds, Stats.MedianAndP90(prev.Where(d => d.AgeSeconds != null).Select(d => d.AgeSeconds!.Value)).P90),
            queue.Count, queue.Count == 0 ? null : queue.Min(x => x.CreatedAt));
        return new ListResult(PeriodDto.Of(period), now, summary, new Attention(inactive, overloaded), uncovered, rows, WeekRows(all.Select(d => d.At), clock));
    }

    // ---- dettaglio di una persona ---------------------------------------------------------

    public static async Task<DetailResult?> BuildDetailAsync(LimbasDb db, Guid userId, NumbersPeriod period, TimeProvider clock, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new Account(u.Id, u.Nickname, u.Email, u.IsSuspended)).SingleOrDefaultAsync(ct);
        if (account is null) return null;
        var languages = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
        var curated = await db.Curators.AsNoTracking().Where(c => c.UserId == userId).Select(c => new { c.LanguageCode, c.CreatedAt }).ToListAsync(ct);
        var data = await LoadAsync(db, userId, clock, ct);
        var all = data.Decisions.Decisions;
        // Chi non è mai stato revisore non ha una pagina.
        if (curated.Count == 0 && all.Count == 0 && data.Actions.Count == 0 && data.Reports.Count == 0) return null;

        var person = PersonOf(account, curated.Select(c => (c.LanguageCode, c.CreatedAt)), languages);
        var inPeriod = all.Where(d => period.Contains(d.At)).ToList();
        var activity = data.ActivityOf(userId).ToList();

        var months = new List<MonthRow>();
        for (var m = new DateOnly(period.From.Year, period.From.Month, 1); m <= period.To; m = m.AddMonths(1))
        {
            var rows = inPeriod.Where(d => d.Day.Year == m.Year && d.Day.Month == m.Month).ToList();
            months.Add(new MonthRow($"{m.Year:0000}-{m.Month:00}", rows.Count(d => d.Outcome == DecisionOutcomes.Approved),
                rows.Count(d => d.Outcome == DecisionOutcomes.Corrected), rows.Count(d => d.Outcome == DecisionOutcomes.Rejected)));
        }
        var byLanguage = inPeriod.GroupBy(d => d.Language).Select(g => Break(g.Key, languages.GetValueOrDefault(g.Key, g.Key), g.ToList()))
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var byType = DecisionTypes.All.Select(t => Break(t, null, inPeriod.Where(d => d.Type == t).ToList())).Where(b => b.Decisions > 0).ToList();

        var closedReports = data.Reports.Where(r => period.Contains(r.At)).ToList();
        var voices = data.Voices.Where(v => period.Contains(v.At)).ToList();
        var other = new OtherWork(
            new ReportsClosed(closedReports.Count, closedReports.Count(r => r.Outcome == "kept"), closedReports.Count(r => r.Outcome == "removed")),
            data.Actions.Count(a => a.Kind == StaffActionKinds.FormCorrected && period.Contains(a.At)),   // senza quelle annullate (ReviewerData)
            new VoicesDecided(voices.Count, voices.Count(v => v.Kept), voices.Count(v => !v.Kept)),
            data.Actions.Count(a => a.Kind == StaffActionKinds.CourseFormChosen && period.Contains(a.At)),
            data.Decisions.Annulled.Count(d => period.Contains(d.At)));

        var ready = await ReadyReasonsAsync(db, languages, ct);
        var rejected = inPeriod.Where(d => d.Outcome == DecisionOutcomes.Rejected && d.Type != DecisionTypes.Culture).ToList();
        var readyCount = rejected.Count(d => ready.TryGetValue(d.Language, out var texts) && texts.Contains((d.Reason ?? "").Trim()));
        // Un gesto annullato con «Annulla» non è fatto: né le decisioni prese su una proposta propria né le correzioni.
        var selfDecided = data.SelfDecisions.Count(x => period.Contains(x.At) && !data.Decisions.Annulled.Any(a => a.ActorId == x.ActorId && a.At == x.At));
        var care = new Care(readyCount, rejected.Count - readyCount, selfDecided);

        // Il denominatore: solo le approvazioni di una forma, che qualcuno può cambiare dopo (non le voci aggiunte a una forma che c'era già).
        var approvals = inPeriod.Where(d => d.IsApproval && d.ProposalId != null && !d.VoiceAdded).ToList();
        var changed = await ChangesAsync(db, userId, approvals, languages, true, ct);
        var totals = Totals(all, period);
        var changedAfter = new ChangedAfter(changed.Count, approvals.Count, approvals.Count == 0 ? null : Math.Round(changed.Count * 100.0 / approvals.Count, 1),
            changed.Take(ChangedItems).Select(c => c.Item).ToList(), Math.Max(0, changed.Count - ChangedItems));
        DateTimeOffset? lastDecision = all.Count == 0 ? null : all.Max(d => d.At);
        DateTimeOffset? lastActivity = activity.Count == 0 ? null : activity.Max();
        return new DetailResult(PeriodDto.Of(period), clock.GetUtcNow(), person, totals, ActiveDays(activity, period), lastDecision, lastActivity,
            months, byLanguage, byType, other, care, changedAfter, WeekRows(all.Select(d => d.At), clock));
    }

    /// <summary>I testi dei motivi pronti, lingua per lingua: quelli scritti dai curatori di quella lingua e quelli di partenza (che citano la lingua).</summary>
    private static async Task<Dictionary<string, HashSet<string>>> ReadyReasonsAsync(LimbasDb db, Dictionary<string, string> languages, CancellationToken ct)
    {
        var own = (await db.RejectionReasons.AsNoTracking().Select(r => new { r.LanguageCode, r.Text }).ToListAsync(ct)).ToLookup(r => r.LanguageCode, r => r.Text.Trim());
        return languages.ToDictionary(l => l.Key, l => own[l.Key].Concat(ReviewEndpoints.DefaultReasons(l.Value).Select(r => r.Text)).ToHashSet());
    }

    // ---- «cambiate dopo» ------------------------------------------------------------------

    private sealed record Change(ChangedItem Item, Guid ChangedById);

    /// <summary>
    /// Le approvazioni della persona che un'altra persona dello staff ha cambiato dopo: corretta nella grafia, sostituita da un'altra forma o tolta.
    /// Un cambiamento annullato da chi lo aveva fatto non conta. Non è un voto sulla persona.
    /// </summary>
    private static async Task<List<Change>> ChangesAsync(LimbasDb db, Guid actor, List<StaffDecision> approvals, Dictionary<string, string> languages, bool withNames, CancellationToken ct)
    {
        var ids = approvals.Select(a => a.ProposalId!.Value).Distinct().ToList();
        if (ids.Count == 0) return [];
        var events = await db.ProposalEvents.AsNoTracking()
            .Where(e => ids.Contains(e.ProposalId) && e.ActorId != null && e.ActorId != actor
                        && ((e.ToStatus == ProposalStatus.Superseded && e.Reason != null && e.Reason.StartsWith("scelta:")) || e.ToStatus == ProposalStatus.Removed || e.Reason == "annullata"))
            .Select(e => new { e.Id, e.ProposalId, ActorId = e.ActorId!.Value, e.At, e.FromStatus, e.ToStatus, e.Reason }).ToListAsync(ct);
        var hits = new List<(StaffDecision Approval, Guid ChangerId, DateTimeOffset At, string Kind, string? Reason, Guid? Winner)>();
        foreach (var a in approvals.OrderBy(a => a.At))
        {
            var mine = events.Where(e => e.ProposalId == a.ProposalId && e.At > a.At).OrderBy(e => e.At).ToList();
            foreach (var c in mine.Where(e => e.Reason != "annullata" && e.FromStatus == ProposalStatus.Approved))
            {
                if (mine.Any(u => u.Reason == "annullata" && u.ActorId == c.ActorId && u.At >= c.At && u.FromStatus == c.ToStatus)) continue;
                Guid? winner = c.ToStatus == ProposalStatus.Superseded && Guid.TryParse(c.Reason!["scelta:".Length..], out var w) ? w : null;
                hits.Add((a, c.ActorId, c.At, c.ToStatus == ProposalStatus.Removed ? "removed" : "replaced", c.ToStatus == ProposalStatus.Removed ? c.Reason : null, winner));
                break;
            }
        }
        if (hits.Count == 0) return [];

        // Una forma sostituita è «corretta» se la nuova nasce da una correzione di questa.
        var winners = hits.Where(h => h.Winner != null).Select(h => h.Winner!.Value).Distinct().ToList();
        var corrections = winners.Count == 0 ? [] : await db.ProposalEvents.AsNoTracking()
            .Where(e => winners.Contains(e.ProposalId) && e.Reason != null && e.Reason.StartsWith("correzione:")).Select(e => new { e.ProposalId, e.Reason }).ToListAsync(ct);
        var hitIds = hits.Select(h => h.Approval.ProposalId!.Value).Distinct().ToList();
        var proposals = await (from p in db.Proposals.AsNoTracking() join u in db.Units.AsNoTracking() on p.UnitId equals u.Id where hitIds.Contains(p.Id)
                               select new { p.Id, p.Text, p.LanguageCode, UnitText = u.Text }).ToDictionaryAsync(p => p.Id, ct);
        var removedIds = hits.Where(h => h.Kind == "removed").Select(h => h.Approval.ProposalId!.Value).ToList();
        var reportReasons = removedIds.Count == 0 ? [] : await db.Reports.AsNoTracking().Where(r => removedIds.Contains(r.ProposalId) && r.Outcome == "removed")
            .OrderBy(r => r.ClosedAt).Select(r => new { r.ProposalId, r.Reason }).ToListAsync(ct);
        var names = withNames ? await NamesAsync(db, hits.Select(h => h.ChangerId), ct) : [];

        return hits.OrderByDescending(h => h.At).Select(h =>
        {
            var id = h.Approval.ProposalId!.Value;
            var p = proposals[id];
            var kind = h.Kind == "removed" ? "removed"
                : h.Winner is { } w && corrections.Any(c => c.ProposalId == w && c.Reason == $"correzione:{id}") ? "corrected" : "replaced";
            var item = new ChangedItem(id, p.LanguageCode, languages.GetValueOrDefault(p.LanguageCode, p.LanguageCode), h.Approval.Type,
                h.Approval.Type == DecisionTypes.Words ? p.UnitText : null, p.Text, h.Approval.At, kind, h.At,
                withNames ? names.GetValueOrDefault(h.ChangerId, NoNameLabel) : null, withNames ? h.Reason : null,
                kind == "removed" ? reportReasons.FirstOrDefault(r => r.ProposalId == id)?.Reason : null);
            return new Change(item, h.ChangerId);
        }).ToList();
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(LimbasDb db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).Select(u => new { u.Id, u.Nickname, u.Email }).ToListAsync(ct);
        return users.ToDictionary(u => u.Id, u => AdminEndpoints.IsAnonymous(u.Email) ? LeftLabel : u.Nickname ?? NoNameLabel);
    }

    // ---- «I tuoi numeri» ------------------------------------------------------------------

    /// <summary>I numeri di chi chiede: i suoi, e dei totali delle sue lingue senza nomi. Mai i numeri di un altro.</summary>
    public static async Task<MeResult> BuildMeAsync(LimbasDb db, Guid me, NumbersPeriod period, TimeProvider clock, CancellationToken ct)
    {
        var languages = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
        var mineCodes = await db.Curators.AsNoTracking().Where(c => c.UserId == me).Select(c => c.LanguageCode).ToListAsync(ct);
        var data = await LoadAsync(db, me, clock, ct);
        var all = data.Decisions.Decisions;
        var inPeriod = all.Where(d => period.Contains(d.At)).ToList();

        // I totali delle sue lingue: solo numeri, nessun nome.
        var staffDecisions = (await StaffDecisions.LoadAsync(db, period.Start, period.End, null, ct)).Decisions;
        // Il totale dello staff solo con almeno tre curatori: con due, togliendo i propri numeri si leggerebbero quelli dell'altro.
        var pending = (await PendingAsync(db, ct)).Where(p => mineCodes.Contains(p.Language)).ToList();
        var curatorCounts = await (from c in db.Curators.AsNoTracking() join u in db.Users.AsNoTracking() on c.UserId equals u.Id
                                   where mineCodes.Contains(c.LanguageCode) && !u.IsSuspended group c by c.LanguageCode into g select new { Code = g.Key, N = g.Count() }).ToListAsync(ct);
        var langs = mineCodes.Select(c =>
        {
            var p = pending.Where(x => x.Language == c).ToList();
            var curators = curatorCounts.FirstOrDefault(x => x.Code == c)?.N ?? 0;
            return new MyLanguage(c, languages.GetValueOrDefault(c, c), p.Count, p.Count == 0 ? null : p.Min(x => x.CreatedAt), curators,
                curators >= MinCuratorsForStaffTotal ? staffDecisions.Count(d => d.Language == c) : null);
        }).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        var approvals = inPeriod.Where(d => d.IsApproval && d.ProposalId != null && !d.VoiceAdded).ToList();
        var changed = await ChangesAsync(db, me, approvals, languages, false, ct);
        var changedAfter = new MyChangedAfter(changed.Count, approvals.Count,
            changed.Take(ChangedItems).Select(c => new MyChange(c.Item.Language, c.Item.LanguageName, c.Item.Type, c.Item.UnitText, c.Item.Text, c.Item.ApprovedAt, c.Item.Change, c.Item.ChangedAt)).ToList(),
            Math.Max(0, changed.Count - ChangedItems));
        var byLanguage = inPeriod.GroupBy(d => d.Language).Select(g => Break(g.Key, languages.GetValueOrDefault(g.Key, g.Key), g.ToList()))
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new MeResult(PeriodDto.Of(period), clock.GetUtcNow(), Totals(all, period), ActiveDays(data.ActivityOf(me), period),
            all.Count == 0 ? null : all.Max(d => d.At), byLanguage, WeekRows(all.Select(d => d.At), clock), langs, changedAfter,
            data.Decisions.Annulled.Count(d => period.Contains(d.At)));
    }
}
