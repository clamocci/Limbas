// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Numbers;

/// <summary>Una segnalazione chiusa (una riga per gesto: più segnalazioni chiuse insieme sullo stesso oggetto sono una chiusura sola).</summary>
public sealed record ClosedReport(Guid ActorId, DateTimeOffset At, string Target, string? Outcome);

/// <summary>Un'azione dello staff che è lavoro sulle parole (non gestione di persone, non ascolti).</summary>
public sealed record WorkAction(Guid ActorId, DateTimeOffset At, string Kind, Guid? ProposalId = null);

/// <summary>
/// Una voce decisa. Le voci approvate o rifiutate insieme alla forma non hanno una riga nel registro dello staff (la decisione sta nella riga della voce, che
/// «Annulla» rimette in attesa); una voce tolta riscrive chi e quando, quindi di una voce poi tolta resta solo la rimozione (di chi l'ha tolta).
/// </summary>
public sealed record DecidedVoice(Guid ActorId, DateTimeOffset At, bool Kept);

/// <summary>Tutto ciò che il lavoro dei revisori legge, in [Since, Until) e, se c'è, per una sola persona: decisioni, segnalazioni chiuse, azioni, voci.</summary>
public sealed class ReviewerData
{
    /// <summary>Le azioni che contano come lavoro. Esclusi gli ascolti delle voci (nessuna decisione) e tutta la gestione di persone, inviti e permessi.</summary>
    public static readonly string[] WorkKinds =
    [
        StaffActionKinds.FormCorrected, StaffActionKinds.MeaningMoved, StaffActionKinds.FormRemoved, StaffActionKinds.VoiceRemoved,
        StaffActionKinds.CourseFormChosen, StaffActionKinds.CultureApproved, StaffActionKinds.CultureRejected, StaffActionKinds.CultureRemoved, StaffActionKinds.CultureCorrected,
        StaffActionKinds.ReportsClosed, StaffActionKinds.CultureReportsClosed, StaffActionKinds.PhraseAdded, StaffActionKinds.PhraseRemoved,
        StaffActionKinds.WordRemoved,
    ];

    public required StaffDecisions.Loaded Decisions { get; init; }
    public required List<ClosedReport> Reports { get; init; }
    public required List<WorkAction> Actions { get; init; }
    public required List<DecidedVoice> Voices { get; init; }
    public required List<(Guid ActorId, DateTimeOffset At)> SelfDecisions { get; init; }

    public static async Task<ReviewerData> LoadAsync(LimbasDb db, DateTimeOffset since, DateTimeOffset until, Guid? actor, CancellationToken ct)
    {
        var decisions = await StaffDecisions.LoadAsync(db, since, until, actor, ct);
        var reports = await db.Reports.AsNoTracking()
            .Where(r => r.ClosedById != null && (actor == null || r.ClosedById == actor) && r.ClosedAt >= since && r.ClosedAt < until)
            .Select(r => new { Actor = r.ClosedById!.Value, At = r.ClosedAt!.Value, Target = r.ProposalId.ToString(), r.Outcome }).ToListAsync(ct);
        var cultureReports = await db.CultureReports.AsNoTracking()
            .Where(r => r.ClosedById != null && (actor == null || r.ClosedById == actor) && r.ClosedAt >= since && r.ClosedAt < until)
            .Select(r => new { Actor = r.ClosedById!.Value, At = r.ClosedAt!.Value, Target = r.ItemId, r.Outcome }).ToListAsync(ct);
        var closed = reports.Concat(cultureReports).GroupBy(r => (r.Actor, r.At, r.Target))
            .Select(g => new ClosedReport(g.Key.Actor, g.Key.At, g.Key.Target, g.First().Outcome)).ToList();
        var actions = await db.StaffActions.AsNoTracking()
            .Where(a => WorkKinds.Contains(a.Kind) && (actor == null || a.ActorId == actor) && a.At >= since && a.At < until)
            .Select(a => new WorkAction(a.ActorId, a.At, a.Kind, a.ProposalId)).ToListAsync(ct);
        actions = await WithoutUndoneCorrectionsAsync(db, actions, ct);
        var self = await db.StaffActions.AsNoTracking()
            .Where(a => a.Kind == StaffActionKinds.SelfDecision && (actor == null || a.ActorId == actor) && a.At >= since && a.At < until)
            .Select(a => new { a.ActorId, a.At }).ToListAsync(ct);
        var voices = await db.Recordings.AsNoTracking()
            .Where(r => r.DecidedById != null && (actor == null || r.DecidedById == actor) && r.DecidedAt >= since && r.DecidedAt < until
                        && (r.Status == RecordingStatus.Approved || r.Status == RecordingStatus.Rejected || r.Status == RecordingStatus.Removed))
            .Select(r => new DecidedVoice(r.DecidedById!.Value, r.DecidedAt!.Value, r.Status == RecordingStatus.Approved)).ToListAsync(ct);
        return new ReviewerData
        {
            Decisions = decisions, Reports = closed, Actions = actions, Voices = voices,
            SelfDecisions = self.Select(s => (s.ActorId, s.At)).ToList(),
        };
    }

    /// <summary>Una correzione di grafia che la stessa persona ha poi annullato con «Annulla» non è lavoro fatto.</summary>
    private static async Task<List<WorkAction>> WithoutUndoneCorrectionsAsync(LimbasDb db, List<WorkAction> actions, CancellationToken ct)
    {
        var ids = actions.Where(a => a.Kind == StaffActionKinds.FormCorrected && a.ProposalId != null).Select(a => a.ProposalId!.Value).Distinct().ToList();
        if (ids.Count == 0) return actions;
        var undone = await db.ProposalEvents.AsNoTracking()
            .Where(e => ids.Contains(e.ProposalId) && e.Reason == "annullata" && e.ActorId != null && e.FromStatus == ProposalStatus.Approved)
            .Select(e => new { e.Id, e.ProposalId, ActorId = e.ActorId!.Value, e.At }).ToListAsync(ct);
        var used = new HashSet<Guid>();
        var kept = new List<WorkAction>();
        foreach (var a in actions.OrderBy(a => a.At))
        {
            var cancel = a.Kind == StaffActionKinds.FormCorrected && a.ProposalId != null
                ? undone.Where(u => !used.Contains(u.Id) && u.ProposalId == a.ProposalId && u.ActorId == a.ActorId && u.At >= a.At).OrderBy(u => u.At).FirstOrDefault() : null;
            if (cancel is null) kept.Add(a); else used.Add(cancel.Id);
        }
        return kept;
    }

    /// <summary>Le date (a Roma) in cui la persona ha lavorato: una decisione, una segnalazione chiusa o un'azione sulle parole.</summary>
    public IEnumerable<DateTimeOffset> ActivityOf(Guid actor) =>
        Decisions.Decisions.Where(d => d.ActorId == actor).Select(d => d.At)
            .Concat(Reports.Where(r => r.ActorId == actor).Select(r => r.At))
            .Concat(Actions.Where(a => a.ActorId == actor).Select(a => a.At));
}
