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
        files.AddRange(await HandOverAsync(db, p, now, ct));
        return files;
    }

    /// <summary>Passa la proposta al primo sostegno che può riceverla; senza erede ritira le voci dei sostenitori e le toglie dai loro sostegni. Torna i file delle voci ritirate.</summary>
    private static async Task<List<string?>> HandOverAsync(LimbasDb db, Proposal original, DateTimeOffset now, CancellationToken ct)
    {
        // I sostegni si leggono saltando le righe che qualcuno sta già toccando (chi cancella l'account le toglie): mai attesa, quindi mai stallo con l'ordine utente → frase.
        var rows = await db.Supports.FromSqlInterpolated($"SELECT * FROM limbas.supports WHERE \"ProposalId\" = {original.Id} FOR UPDATE SKIP LOCKED").ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => db.Supports.Any(s => s.ProposalId == original.Id && s.UserId == u.Id))
            .Select(u => new { u.Id, u.IsSuspended, u.Nickname, u.ConsentAt }).ToDictionaryAsync(u => u.Id, ct);
        var supports = rows.Where(r => users.ContainsKey(r.UserId)).Select(r => (Support: r, User: users[r.UserId]))
            .OrderBy(x => x.Support.CreatedAt != null).ThenBy(x => x.Support.CreatedAt).ThenBy(x => x.Support.UserId).ToList();
        // L'erede si sceglie bloccandone la riga utente senza aspettare: chi sta cancellando l'account o inviando una voce si salta e passa il prossimo.
        (Support Support, Guid UserId)? heir = null;
        foreach (var candidate in supports.Where(x => !x.User.IsSuspended && !string.IsNullOrEmpty(x.User.Nickname) && x.User.ConsentAt != null))
        {
            var locked = await db.Users.FromSqlInterpolated($"SELECT * FROM limbas.users WHERE \"Id\" = {candidate.User.Id} AND \"IsSuspended\" = false AND \"Nickname\" IS NOT NULL AND \"ConsentAt\" IS NOT NULL FOR UPDATE SKIP LOCKED")
                .AsNoTracking().AnyAsync(ct);
            if (!locked) continue;
            heir = (candidate.Support, candidate.User.Id);
            break;
        }
        if (heir is null)
        {
            // Nessuno la riceve: le voci dei sostenitori seguono la proposta ritirata (restarebbero in attesa su niente) e i sostegni non ne portano più.
            var orphans = await db.Recordings.Where(r => r.ProposalId == original.Id && r.Status == RecordingStatus.Pending).ToListAsync(ct);
            var gone = orphans.Select(r => r.FileName).ToList();
            foreach (var r in orphans) { r.Status = RecordingStatus.Withdrawn; r.DecidedAt = now; r.FileName = null; }
            foreach (var x in supports.Where(x => x.Support.RecordingId != null)) x.Support.RecordingId = null;
            await db.SaveChangesAsync(ct);
            return gone;
        }

        var next = new Proposal
        {
            Id = Guid.NewGuid(), UnitId = original.UnitId, LanguageCode = original.LanguageCode, Text = original.Text, AuthorId = heir.Value.UserId,
            Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = original.CreatedAt, Place = original.Place, IsVariant = original.IsVariant,
        };
        db.Proposals.Add(next);
        db.ProposalEvents.Add(new ProposalEvent
            { Id = Guid.NewGuid(), ProposalId = next.Id, ToStatus = ProposalStatus.Pending, ActorId = heir.Value.UserId, Reason = Prefix + original.Id, At = now });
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
        // I sostegni si spostano con un UPDATE sulla proposta (mai un INSERT: il vincolo sull'utente bloccherebbe su chi sta cancellando l'account e, tenendo noi la frase, farebbe stallo).
        var rowUsers = rows.Select(r => r.UserId).ToList();
        await db.Supports.Where(s => s.ProposalId == original.Id && s.UserId == heir.Value.UserId).ExecuteDeleteAsync(ct);
        await db.Supports.Where(s => s.ProposalId == original.Id && rowUsers.Contains(s.UserId)).ExecuteUpdateAsync(u => u.SetProperty(s => s.ProposalId, next.Id), ct);
        await db.SaveChangesAsync(ct);
        return [];
    }
}
