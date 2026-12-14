// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Auth;

/// <summary>
/// I tempi di conservazione dichiarati nell'informativa (web/src/pages/privacy): se cambiano qui, cambiano anche là.
/// I contenuti approvati e la loro storia restano. Nel dubbio si conserva: ciò che è ancora legato a qualcosa che resta non si tocca.
/// </summary>
public static class Retention
{
    /// <summary>Proposte rifiutate (dalla decisione), segnalazioni chiuse (dalla chiusura) e righe del registro dello staff.</summary>
    public const int Months = 24;
    /// <summary>Un invito mai accettato (dall'ultimo invio).</summary>
    public static readonly TimeSpan UnacceptedInvitations = TimeSpan.FromDays(30);

    public static async Task RunOnceAsync(LimbasDb db, DateTimeOffset now, CancellationToken ct)
    {
        var limit = now.AddMonths(-Months);
        // Prima le segnalazioni: una segnalazione rimasta trattiene la proposta rifiutata a cui si riferisce.
        await db.Reports.Where(r => r.ClosedAt != null && r.ClosedAt < limit).ExecuteDeleteAsync(ct);
        await db.CultureReports.Where(r => r.ClosedAt != null && r.ClosedAt < limit).ExecuteDeleteAsync(ct);
        await RejectedProposalsAsync(db, limit, ct);
        await RejectedCultureAsync(db, limit, ct);
        var invited = now - UnacceptedInvitations;
        await db.CuratorInvitations.Where(i => i.AcceptedAt == null && i.CreatedAt < invited).ExecuteDeleteAsync(ct);
        // Il registro: il database lascia cancellare solo le righe più vecchie di 24 mesi (migration `RegistroConScadenza`).
        // Un giorno di margine: l'orologio e il conto dei mesi dell'applicazione possono scostarsi di poco da quelli del database,
        // e una sola riga troppo giovane farebbe rifiutare tutta la cancellazione.
        var log = limit.AddDays(-1);
        await db.StaffActions.Where(a => a.At < log).ExecuteDeleteAsync(ct);
    }

    /// <summary>Un testo cercato da meno di tre persone in un giorno resta 90 giorni; gli altri 25 mesi.</summary>
    public const int RareSearchDays = 90;
    public const int SearchMonths = 25;
    public const int RareSearchVisitors = 3;

    public static async Task SearchTermsAsync(LimbasDb db, DateTimeOffset now, CancellationToken ct)
    {
        var today = CulturePeriod.Today(now);      // il giorno di Roma, come quello con cui le righe sono scritte
        var (rare, old) = (today.AddDays(-RareSearchDays), today.AddMonths(-SearchMonths));
        await db.SearchDaily.Where(s => s.Day < old || (s.Day < rare && s.Visitors < RareSearchVisitors)).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Le proposte rifiutate delle persone, con le loro voci, i sostegni, la storia e l'unità rimasta vuota se l'aveva creata la proposta.
    /// Quelle arrivate da una fonte (`Import`) restano: senza la riga, il caricamento successivo le rimetterebbe in attesa.
    /// </summary>
    private static async Task RejectedProposalsAsync(LimbasDb db, DateTimeOffset limit, CancellationToken ct)
    {
        var old = await db.Proposals.AsNoTracking()
            .Where(p => p.Status == ProposalStatus.Rejected && p.Origin == ProposalOrigin.User && p.DecidedAt != null && p.DecidedAt < limit)
            .Select(p => new { p.Id, p.UnitId }).ToListAsync(ct);
        if (old.Count == 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var all = old.Select(p => p.Id).ToList();
        var recordings = await db.Recordings.AsNoTracking().Where(r => all.Contains(r.ProposalId) || all.Contains(r.SubmittedProposalId)).ToListAsync(ct);
        var recordingIds = recordings.Select(r => r.Id).ToList();
        var reports = await db.Reports.AsNoTracking()
            .Where(r => all.Contains(r.ProposalId) || (r.RecordingId != null && recordingIds.Contains(r.RecordingId.Value)))
            .Select(r => new { r.ProposalId, r.RecordingId }).ToListAsync(ct);
        var children = await db.Proposals.AsNoTracking().Where(p => p.OriginalProposalId != null && all.Contains(p.OriginalProposalId.Value))
            .Select(p => new { p.Id, Original = p.OriginalProposalId!.Value }).ToListAsync(ct);
        var supports = await db.Supports.AsNoTracking().Where(s => s.RecordingId != null && recordingIds.Contains(s.RecordingId.Value))
            .Select(s => new { s.ProposalId, RecordingId = s.RecordingId!.Value }).ToListAsync(ct);

        // Si tolgono dall'elenco quelle legate a qualcosa che resta, finché non cambia più niente.
        var gone = all.ToHashSet();
        int before;
        do
        {
            before = gone.Count;
            foreach (var r in recordings)
            {
                var dead = r.Status is RecordingStatus.Rejected or RecordingStatus.Withdrawn && r.FileName == null
                    && gone.Contains(r.ProposalId) && gone.Contains(r.SubmittedProposalId)
                    && !reports.Any(x => x.RecordingId == r.Id)
                    && supports.Where(s => s.RecordingId == r.Id).All(s => gone.Contains(s.ProposalId));
                if (!dead) { gone.Remove(r.ProposalId); gone.Remove(r.SubmittedProposalId); }
            }
            foreach (var x in reports) gone.Remove(x.ProposalId);
            foreach (var c in children) if (!gone.Contains(c.Id)) gone.Remove(c.Original);
        } while (gone.Count < before);

        if (gone.Count > 0)
        {
            var ids = gone.ToList();
            var voices = recordings.Where(r => gone.Contains(r.ProposalId)).Select(r => r.Id).ToList();
            await db.Supports.Where(s => ids.Contains(s.ProposalId)).ExecuteDeleteAsync(ct);
            await db.Recordings.Where(r => voices.Contains(r.Id)).ExecuteDeleteAsync(ct);
            await db.ProposalEvents.Where(e => ids.Contains(e.ProposalId)).ExecuteDeleteAsync(ct);
            await db.Proposals.Where(p => ids.Contains(p.Id)).ExecuteDeleteAsync(ct);      // significati e forme se ne vanno a cascata

            // L'unità nata con la proposta (una parola aggiunta, un modo di dire) porta il testo scritto dalla persona: se non ha più niente, va via.
            var units = old.Where(p => gone.Contains(p.Id)).Select(p => p.UnitId).Distinct().ToList();
            await db.Units.Where(u => units.Contains(u.Id)
                    && (u.ProjectId == PhraseProjects.SayingsId || (u.AddedByPeople && u.Priority == 0 && !u.Core))
                    && !db.Proposals.Any(p => p.UnitId == u.Id)
                    && !db.UnitKeys.Any(k => k.UnitId == u.Id)
                    && !db.CourseCards.Any(c => c.UnitId == u.Id || c.WordUnitId == u.Id))
                .ExecuteDeleteAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    /// <summary>I contributi di «Cultura» rifiutati (righe, argomenti e segnalazioni a cascata) e l'autore rimasto senza niente.</summary>
    private static async Task RejectedCultureAsync(LimbasDb db, DateTimeOffset limit, CancellationToken ct)
    {
        var rejected = db.CultureItems.Where(i => i.SourceFile == CultureContributions.SourceFile && i.Status == CultureStatus.Rejected
            && i.DecidedAt != null && i.DecidedAt < limit && !db.CultureReports.Any(r => r.ItemId == i.Id));
        var authors = await rejected.Where(i => i.AuthorId != null).Select(i => i.AuthorId!.Value).Distinct().ToListAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Le letture dei testi che se ne vanno (il file è già stato tolto col rifiuto; se ci fosse ancora, la riga resta senza elemento e la toglie la pulizia).
        await db.CultureReadings.Where(r => r.FileName == null && rejected.Any(i => i.Id == r.ItemId)).ExecuteDeleteAsync(ct);
        await rejected.ExecuteDeleteAsync(ct);
        if (authors.Count > 0)
            await db.CultureAuthors.Where(a => authors.Contains(a.Id) && !db.CultureItems.Any(i => i.AuthorId == a.Id)).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }
}
