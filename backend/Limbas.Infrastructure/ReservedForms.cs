// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure;

/// <summary>
/// Il cancello sul materiale non autorizzato. In produzione non si pubblicano: le forme e i modi di dire di proprietà
/// riservata (lo standard del sassarese) senza `Publication:AllowReservedForms=true`, cioè senza il permesso scritto; le forme prese
/// dal Wikizionario italiano mai, quel permesso non le riguarda.
/// </summary>
public static class ReservedForms
{
    public const string ExcludedReason = "riservata: esclusa dalla pubblicazione";

    private static IQueryable<Proposal> Blocked(LimbasDb db, bool allowReserved) => db.Proposals.Where(p =>
        (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Superseded)
        && ((!allowReserved && p.License == FormLicenses.Reserved) || p.SourceUrl!.Contains(FormLicenses.UnauthorizedHost)));

    /// <summary>Quante forme impediscono di andare in rete.</summary>
    public static Task<int> CountAsync(LimbasDb db, bool allowReserved = false, CancellationToken ct = default) => Blocked(db, allowReserved).CountAsync(ct);

    /// <summary>Le toglie tutte dalla pubblicazione (restano nella storia come «tolte»). Si può rilanciare.</summary>
    public static async Task<int> ExcludeAsync(LimbasDb db, CancellationToken ct = default)
    {
        var rows = await Blocked(db, allowReserved: false).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        foreach (var p in rows)
        {
            db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = p.Id, FromStatus = p.Status, ToStatus = ProposalStatus.Removed, Reason = ExcludedReason, At = now });
            p.Status = ProposalStatus.Removed;
        }
        await db.SaveChangesAsync(ct);
        await CourseChoices.PruneAsync(db, ct);
        return rows.Count;
    }
}
