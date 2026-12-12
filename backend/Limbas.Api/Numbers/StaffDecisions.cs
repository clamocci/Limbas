// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Numbers;

/// <summary>
/// Una decisione di revisione: chi, quando, su che lingua, di che tipo, con che esito e quanto aspettava la proposta.
/// `Age` è l'età della proposta quando è stata decisa (per una corretta, quella dell'originale): non la velocità di chi decide.
/// `VoiceAdded` = una voce aggiunta a una forma che c'era già: conta come approvazione ma non è una forma che qualcuno possa cambiare dopo.
/// </summary>
public sealed record StaffDecision(Guid ActorId, DateTimeOffset At, string Language, string Type, string Outcome, Guid? ProposalId, string? ItemId, double? AgeSeconds, string? Reason, bool VoiceAdded = false)
{
    public DateOnly Day => Rome.DayOf(At);
    public bool IsApproval => Outcome is DecisionOutcomes.Approved or DecisionOutcomes.Corrected;
}

public static class DecisionOutcomes
{
    public const string Approved = "approved";
    /// <summary>Corretta nella grafia e approvata: una decisione sola.</summary>
    public const string Corrected = "corrected";
    public const string Rejected = "rejected";
}

public static class DecisionTypes
{
    public const string Words = "words";
    public const string Phrases = "phrases";
    public const string Course = "course";
    public const string Culture = "culture";
    public static readonly string[] All = [Words, Phrases, Course, Culture];
}

/// <summary>
/// L'unico posto dove sta la regola di «che cos'è una decisione» (README «Numeri» §9.2); la usano l'elenco dei revisori, il dettaglio,
/// «I tuoi numeri» e i totali della fase 0. Le decisioni sono le righe di `proposal_events` che approvano o rifiutano (più le voci aggiunte a una forma
/// che c'era già) e i contributi di Cultura decisi, con queste regole:
/// <list type="bullet">
/// <item>quelle annullate dalla stessa persona subito dopo («annullata» sulla stessa proposta) non contano;</item>
/// <item>«Chiudi come copia» (`copia:`) è una decisione rifiutata, con il motivo fisso «Chiusa come copia»; un'unione conta **una** decisione, l'approvazione della scelta
/// (le copie chiuse da `unione:` non sono decisioni);</item>
/// <item>gli spostamenti di significato (`spostata:`) e le righe `scelta:` (una forma messa da parte da un'altra approvazione) non sono decisioni;</item>
/// <item>una proposta nuova nata da `correzione:` conta come «corretta» solo se corregge una proposta in attesa; se corregge una forma già approvata è
/// un'altra attività dello staff, non una decisione;</item>
/// <item>le righe senza persona (caricamenti) non sono di nessuno.</item>
/// </list>
/// Le voci si decidono insieme alla forma e non contano a parte.
/// <para>
/// Le decisioni di Cultura si leggono dal registro dello staff (`culture_approved`/`culture_rejected`, scritto da ogni percorso che decide), non dallo stato
/// attuale dell'elemento: «Rimuovere» riscrive `DecidedBy`/`DecidedAt` e cambierebbe la storia. Dall'elemento si prende solo l'invio (per l'età), se la riga
/// combacia ancora con la decisione; un elemento deciso senza riga nel registro (dati di prima del registro) si legge dal suo stato, come ripiego.
/// </para>
/// </summary>
public static class StaffDecisions
{
    public sealed record Loaded(List<StaffDecision> Decisions, List<StaffDecision> Annulled);

    /// <summary>Le decisioni di una persona nelle ultime 24 ore (`decidedToday`): lo stesso numero ovunque, annullamenti e spostamenti esclusi.</summary>
    public static async Task<int> CountLast24HoursAsync(LimbasDb db, Guid actor, DateTimeOffset now, CancellationToken ct) =>
        (await LoadAsync(db, now.AddHours(-24), now.AddMinutes(1), actor, ct)).Decisions.Count;

    /// <summary>Le decisioni con `At` in [<paramref name="since"/>, <paramref name="until"/>); di una sola persona se <paramref name="actor"/> c'è.</summary>
    public static async Task<Loaded> LoadAsync(LimbasDb db, DateTimeOffset since, DateTimeOffset until, Guid? actor, CancellationToken ct)
    {
        var raw = await (from e in db.ProposalEvents.AsNoTracking()
                         join p in db.Proposals.AsNoTracking() on e.ProposalId equals p.Id
                         join u in db.Units.AsNoTracking() on p.UnitId equals u.Id
                         where e.ActorId != null && (actor == null || e.ActorId == actor) && e.At >= since && e.At < until
                               && (e.FromStatus == null || e.FromStatus != e.ToStatus)
                               && (e.ToStatus == ProposalStatus.Rejected
                                   || (e.ToStatus == ProposalStatus.Approved && (e.Reason == null || e.Reason != "annullata"))
                                   || (e.ToStatus == ProposalStatus.Superseded && e.Reason != null && (e.Reason.StartsWith("voce:") || e.Reason.StartsWith("copia:"))))
                         select new { e.Id, e.ProposalId, ActorId = e.ActorId!.Value, e.At, e.FromStatus, e.ToStatus, e.Reason, p.LanguageCode, p.CreatedAt, p.OriginalProposalId, u.ProjectId })
            .ToListAsync(ct);

        // Le correzioni: se l'originale era in attesa è una decisione («corretta e approvata»), se era già approvata è un'altra attività.
        var originals = raw.Where(r => r.ToStatus == ProposalStatus.Approved && r.Reason != null && r.Reason.StartsWith("correzione:") && r.OriginalProposalId != null)
            .Select(r => r.OriginalProposalId!.Value).Distinct().ToList();
        var replaced = originals.Count == 0 ? [] : await db.ProposalEvents.AsNoTracking()
            .Where(e => originals.Contains(e.ProposalId) && e.ToStatus == ProposalStatus.Superseded && e.Reason != null && e.Reason.StartsWith("scelta:"))
            .Select(e => new { e.ProposalId, e.Reason, e.FromStatus }).ToListAsync(ct);
        var originalCreated = originals.Count == 0 ? [] : await db.Proposals.AsNoTracking().Where(p => originals.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.CreatedAt, ct);

        var candidates = new List<(Guid Event, Guid Proposal, StaffDecision Decision, ProposalStatus To)>();
        foreach (var r in raw)
        {
            var closedAsCopy = r.ToStatus == ProposalStatus.Superseded && r.Reason != null && r.Reason.StartsWith("copia:");
            var outcome = r.ToStatus == ProposalStatus.Rejected || closedAsCopy ? DecisionOutcomes.Rejected : DecisionOutcomes.Approved;
            var created = r.CreatedAt;
            if (r.ToStatus == ProposalStatus.Approved && r.Reason != null && r.Reason.StartsWith("correzione:") && r.OriginalProposalId is { } original)
            {
                var winner = $"scelta:{r.ProposalId}";
                var was = replaced.FirstOrDefault(x => x.ProposalId == original && x.Reason == winner);
                if (was is { FromStatus: ProposalStatus.Approved }) continue;        // correzione di una forma già approvata: non è una decisione
                outcome = DecisionOutcomes.Corrected;
                if (originalCreated.TryGetValue(original, out var c)) created = c;
            }
            var type = r.ProjectId == PhraseProjects.SayingsId || r.ProjectId == PhraseProjects.DailyId ? DecisionTypes.Phrases
                : r.ProjectId == CourseProject.Id ? DecisionTypes.Course : DecisionTypes.Words;
            var reason = closedAsCopy ? "Chiusa come copia" : outcome == DecisionOutcomes.Rejected ? r.Reason : null;
            candidates.Add((r.Id, r.ProposalId, new StaffDecision(r.ActorId, r.At, r.LanguageCode, type, outcome, r.ProposalId, null,
                Math.Max(0, (r.At - created).TotalSeconds), reason, r.ToStatus == ProposalStatus.Superseded && !closedAsCopy), r.ToStatus));
        }

        // «Annulla»: una riga `annullata` della stessa persona sulla stessa proposta, dopo, che parte dallo stato deciso. Una riga annulla una decisione sola.
        var ids = candidates.Select(c => c.Proposal).Distinct().ToList();
        var undone = ids.Count == 0 ? [] : await db.ProposalEvents.AsNoTracking()
            .Where(e => ids.Contains(e.ProposalId) && e.Reason == "annullata" && e.ActorId != null && e.At >= since)
            .Select(e => new { e.Id, e.ProposalId, ActorId = e.ActorId!.Value, e.At, e.FromStatus }).ToListAsync(ct);
        var used = new HashSet<Guid>();
        var decisions = new List<StaffDecision>();
        var annulled = new List<StaffDecision>();
        foreach (var c in candidates.OrderBy(c => c.Decision.At))
        {
            var cancel = undone.Where(u => !used.Contains(u.Id) && u.ProposalId == c.Proposal && u.ActorId == c.Decision.ActorId && u.At >= c.Decision.At && u.FromStatus == c.To)
                .OrderBy(u => u.At).FirstOrDefault();
            if (cancel is null) decisions.Add(c.Decision);
            else { used.Add(cancel.Id); annulled.Add(c.Decision); }
        }

        // Cultura: la decisione è la riga del registro (chi, quando, esito, motivo); l'invio, per il tempo, si prende dall'elemento se è ancora quello.
        var cultureActions = await db.StaffActions.AsNoTracking()
            .Where(a => (a.Kind == StaffActionKinds.CultureApproved || a.Kind == StaffActionKinds.CultureRejected) && a.LanguageCode != null
                        && (actor == null || a.ActorId == actor) && a.At >= since && a.At < until)
            .Select(a => new { a.ActorId, a.At, Language = a.LanguageCode!, a.Kind, a.Reason }).ToListAsync(ct);
        var items = await db.CultureItems.AsNoTracking()
            .Where(i => i.DecidedBy != null && (actor == null || i.DecidedBy == actor) && i.DecidedAt >= since && i.DecidedAt < until
                        && (i.Status == CultureStatus.Approved || i.Status == CultureStatus.Rejected))
            .Select(i => new { i.Id, DecidedBy = i.DecidedBy!.Value, DecidedAt = i.DecidedAt!.Value, i.LanguageCode, i.Status, i.SubmittedAt, i.DecisionNote }).ToListAsync(ct);
        var itemAt = items.GroupBy(i => (i.DecidedBy, i.DecidedAt)).ToDictionary(g => g.Key, g => g.First());
        var logged = new HashSet<(Guid, DateTimeOffset)>();
        foreach (var a in cultureActions)
        {
            logged.Add((a.ActorId, a.At));
            var item = itemAt.GetValueOrDefault((a.ActorId, a.At));
            var rejected = a.Kind == StaffActionKinds.CultureRejected;
            decisions.Add(new StaffDecision(a.ActorId, a.At, a.Language, DecisionTypes.Culture, rejected ? DecisionOutcomes.Rejected : DecisionOutcomes.Approved, null,
                item?.Id, item?.SubmittedAt is { } s ? Math.Max(0, (a.At - s).TotalSeconds) : null, rejected ? a.Reason : null));
        }
        decisions.AddRange(items.Where(i => !logged.Contains((i.DecidedBy, i.DecidedAt))).Select(i => new StaffDecision(i.DecidedBy, i.DecidedAt, i.LanguageCode,
            DecisionTypes.Culture, i.Status == CultureStatus.Approved ? DecisionOutcomes.Approved : DecisionOutcomes.Rejected, null, i.Id,
            i.SubmittedAt is { } s ? Math.Max(0, (i.DecidedAt - s).TotalSeconds) : null, i.Status == CultureStatus.Rejected ? i.DecisionNote : null)));
        return new Loaded(decisions, annulled);
    }
}
