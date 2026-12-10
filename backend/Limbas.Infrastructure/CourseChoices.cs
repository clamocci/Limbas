// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure;

/// <summary>
/// La scelta del corso segue la forma, non la persona che l'ha scelta: se la forma viene corretta la scelta passa alla nuova,
/// se non è più approvata (tolta, annullata, spostata, esclusa dalla pubblicazione) sparisce. Si chiama dentro la transazione
/// che cambia la proposta, così non esiste un istante in cui una scelta punta a una forma che non c'è.
/// </summary>
public static class CourseChoices
{
    /// <summary>Una forma approvata è stata sostituita da una corretta: la scelta va con lei.</summary>
    public static Task FollowAsync(LimbasDb db, Guid oldProposal, Guid newProposal, CancellationToken ct) =>
        db.CourseChoices.Where(c => c.ProposalId == oldProposal).ExecuteUpdateAsync(s => s.SetProperty(c => c.ProposalId, newProposal), ct);

    /// <summary>
    /// Toglie le scelte che non valgono più: la proposta non è approvata, o non è più di quella unità e lingua.
    /// Una sola regola per tutti i punti che cambiano una proposta approvata; si può chiamare quante volte si vuole.
    /// </summary>
    public static Task<int> PruneAsync(LimbasDb db, CancellationToken ct) =>
        db.CourseChoices.Where(c => !db.Proposals.Any(p => p.Id == c.ProposalId && p.Status == Domain.ProposalStatus.Approved
                && p.UnitId == c.UnitId && p.LanguageCode == c.LanguageCode))
            .ExecuteDeleteAsync(ct);
}
