// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Numbers;

/// <summary>Una segnalazione chiusa (una riga per gesto: più segnalazioni chiuse insieme sullo stesso oggetto sono una chiusura sola).</summary>
public sealed record ClosedReport(Guid ActorId, DateTimeOffset At, string Target, string? Outcome);

/// <summary>Un'azione dello staff che è lavoro sulle parole (non gestione di persone, non ascolti).</summary>
public sealed record WorkAction(Guid ActorId, DateTimeOffset At, string Kind);

public sealed record DecidedVoice(Guid ActorId, DateTimeOffset At, bool Kept);

/// <summary>Tutto ciò che il lavoro dei revisori legge, in [Since, Until) e, se c'è, per una sola persona: decisioni, segnalazioni chiuse, azioni, voci.</summary>
public sealed class ReviewerData
{
    /// <summary>Le azioni che contano come lavoro. Esclusi gli ascolti delle voci (nessuna decisione) e tutta la gestione di persone, inviti e permessi.</summary>
    public static readonly string[] WorkKinds =
    [
        StaffActionKinds.FormCorrected, StaffActionKinds.MeaningMoved, StaffActionKinds.FormRemoved, StaffActionKinds.VoiceRemoved,
        StaffActionKinds.CourseFormChosen, StaffActionKinds.CultureApproved, StaffActionKinds.CultureRejected, StaffActionKinds.CultureRemoved,
        StaffActionKinds.ReportsClosed, StaffActionKinds.CultureReportsClosed, StaffActionKinds.PhraseAdded, StaffActionKinds.PhraseRemoved,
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
            .Select(a => new WorkAction(a.ActorId, a.At, a.Kind)).ToListAsync(ct);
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

    /// <summary>Le date (a Roma) in cui la persona ha lavorato: una decisione, una segnalazione chiusa o un'azione sulle parole.</summary>
    public IEnumerable<DateTimeOffset> ActivityOf(Guid actor) =>
        Decisions.Decisions.Where(d => d.ActorId == actor).Select(d => d.At)
            .Concat(Reports.Where(r => r.ActorId == actor).Select(r => r.At))
            .Concat(Actions.Where(a => a.ActorId == actor).Select(a => a.At));
}
