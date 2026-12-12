// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Chi ha proposto per primo ritira: la proposta passa a chi la sostiene (il sostegno diventa proposta, voce compresa).
/// Il ritiro prende `units FOR UPDATE` e poi `proposals ... FOR UPDATE`, l'ordine di approva e rifiuta.
/// </summary>
internal static class ProposalHandover
{
    public const string Prefix = "sostegno:";

    /// <summary>
    /// Ritira la proposta in attesa di <paramref name="authorId"/> e la passa al primo sostegno che può riceverla.
    /// Restituisce null se non è ritirabile (già decisa o non sua); altrimenti i file delle voci da cancellare dopo il commit.
    /// Chi chiama ha già aperto la transazione.
    /// </summary>
    public static async Task<List<string?>?> WithdrawAsync(LimbasDb db, Guid proposalId, Guid authorId, DateTimeOffset now, CancellationToken ct)
    {
        var unitId = await db.Proposals.AsNoTracking().Where(p => p.Id == proposalId).Select(p => (Guid?)p.UnitId).SingleOrDefaultAsync(ct);
        if (unitId is null) return null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {unitId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.proposals WHERE \"UnitId\" = {unitId} FOR UPDATE", ct);
        var p = await db.Proposals.SingleOrDefaultAsync(x => x.Id == proposalId && x.AuthorId == authorId && x.Status == ProposalStatus.Pending, ct);
        if (p is null) return null;

        p.Status = ProposalStatus.Withdrawn;
        db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = p.Id, FromStatus = ProposalStatus.Pending, ToStatus = ProposalStatus.Withdrawn, ActorId = authorId, At = now });
        // Si ritira solo la voce di chi ha proposto; quelle di chi sostiene restano e seguono la proposta.
        var voices = await db.Recordings.Where(r => r.ProposalId == p.Id && r.Status == RecordingStatus.Pending && r.AuthorId == authorId).ToListAsync(ct);
        var files = voices.Select(r => r.FileName).ToList();
        foreach (var r in voices) { r.Status = RecordingStatus.Withdrawn; r.DecidedAt = now; r.FileName = null; }
        await db.SaveChangesAsync(ct);
        await HandOverAsync(db, p, now, ct);
        return files;
    }

    private static async Task HandOverAsync(LimbasDb db, Proposal original, DateTimeOffset now, CancellationToken ct)
    {
        var supports = await (from s in db.Supports join u in db.Users on s.UserId equals u.Id
                              where s.ProposalId == original.Id
                              orderby s.CreatedAt != null, s.CreatedAt, s.UserId
                              select new { Support = s, u.IsSuspended, u.Nickname, u.ConsentAt }).ToListAsync(ct);
        var heir = supports.FirstOrDefault(x => !x.IsSuspended && !string.IsNullOrEmpty(x.Nickname) && x.ConsentAt != null);
        if (heir is null) return;

        var next = new Proposal
        {
            Id = Guid.NewGuid(), UnitId = original.UnitId, LanguageCode = original.LanguageCode, Text = original.Text, AuthorId = heir.Support.UserId,
            Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = original.CreatedAt, Place = original.Place, IsVariant = original.IsVariant,
        };
        db.Proposals.Add(next);
        db.ProposalEvents.Add(new ProposalEvent
            { Id = Guid.NewGuid(), ProposalId = next.Id, ToStatus = ProposalStatus.Pending, ActorId = heir.Support.UserId, Reason = Prefix + original.Id, At = now });
        if (await db.WordDetails.AsNoTracking().SingleOrDefaultAsync(d => d.ProposalId == original.Id, ct) is { } word)
            db.WordDetails.Add(new WordDetail { ProposalId = next.Id, Meaning = word.Meaning });
        if (await db.Sayings.AsNoTracking().SingleOrDefaultAsync(d => d.ProposalId == original.Id, ct) is { } saying)
            db.Sayings.Add(saying.For(next.Id));
        var forms = await db.ProposalForms.AsNoTracking().Where(f => f.ProposalId == original.Id).ToListAsync(ct);
        db.ProposalForms.AddRange(forms.Select(f => new ProposalForm { ProposalId = next.Id, Key = f.Key, Text = f.Text }));
        await db.SaveChangesAsync(ct);

        // Le voci seguono la proposta; i sostegni si rifanno sulla nuova (prima si tolgono i vecchi: l'indice sulla voce è unico).
        var recordingIds = supports.Where(x => x.Support.RecordingId != null).Select(x => x.Support.RecordingId!.Value).ToList();
        foreach (var r in await db.Recordings.Where(r => recordingIds.Contains(r.Id)).ToListAsync(ct)) { r.ProposalId = next.Id; r.SubmittedProposalId = next.Id; }
        db.Supports.RemoveRange(supports.Select(x => x.Support));
        await db.SaveChangesAsync(ct);
        db.Supports.AddRange(supports.Where(x => x.Support.UserId != heir.Support.UserId)
            .Select(x => new Support { ProposalId = next.Id, UserId = x.Support.UserId, CreatedAt = x.Support.CreatedAt, RecordingId = x.Support.RecordingId }));
        await db.SaveChangesAsync(ct);
    }
}
