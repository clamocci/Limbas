// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure;

public static class StaffLog
{
    /// <summary>Aggiunge una riga al registro dello staff; la salva chi chiama, nella stessa transazione dell'azione.</summary>
    public static void Record(this LimbasDb db, DateTimeOffset at, Guid actor, string kind, Guid? target = null, string? language = null,
        Guid? proposal = null, string? detail = null, string? reason = null, Guid? invitation = null,
        Guid? recording = null) =>
        db.StaffActions.Add(new StaffAction
        {
            Id = Guid.NewGuid(), At = at, ActorId = actor, Kind = kind, TargetUserId = target, LanguageCode = language,
            ProposalId = proposal, Detail = detail is { Length: > 300 } ? detail[..300] : detail, Reason = reason, InvitationId = invitation, RecordingId = recording,
        });

    /// <summary>
    /// Un altro curatore di questa lingua può decidere? Contano solo quelli che possono davvero farlo (profilo completo, non sospesi).
    /// Se no, chi è curatore decide anche le proprie proposte, e resta segnato.
    /// </summary>
    public static Task<bool> AnotherCuratorAsync(this LimbasDb db, Guid me, string language, CancellationToken ct) =>
        (from c in db.Curators
         join u in db.Users on c.UserId equals u.Id
         where c.LanguageCode == language && c.UserId != me && !u.IsSuspended && u.ConsentAt != null && u.Nickname != null
         select c.UserId).AnyAsync(ct);
}
