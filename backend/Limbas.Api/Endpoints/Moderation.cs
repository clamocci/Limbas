// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Segnalazioni e rimozioni: le fa il curatore di quella lingua, o chi amministra per tutte.</summary>
internal static class Moderation
{
    public static async Task<bool> CanModerateAsync(LimbasDb db, User user, string language, CancellationToken ct) =>
        user.IsAdmin || await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == language, ct);
}
