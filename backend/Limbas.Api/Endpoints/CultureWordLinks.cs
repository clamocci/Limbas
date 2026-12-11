// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Le parole collegate alle schede delle curiosità: una parola ha un'unità dell'archivio se in quella lingua ha una forma approvata e pubblica
/// (stesso testo senza maiuscole né accenti) su un'unità accesa dell'archivio o delle parole locali. Una interrogazione per scheda intera, mai una per parola.
/// </summary>
public static class CultureWordLinks
{
    private sealed class Hit
    {
        public string Language { get; set; } = "";
        public string Key { get; set; } = "";
        public Guid UnitId { get; set; }
    }

    /// <summary>(lingua, parola normalizzata) → unità. Dove più unità hanno la stessa forma vince la prima approvata.</summary>
    public static async Task<Dictionary<(string Language, string Key), Guid>> Resolve(LimbasDb db, IEnumerable<(string Language, string Word)> words, CancellationToken ct)
    {
        var wanted = words.Select(w => (w.Language, Key: CultureKeys.Fold(w.Word))).Distinct().ToList();
        var result = new Dictionary<(string, string), Guid>();
        if (wanted.Count == 0) return result;
        var languages = wanted.Select(w => w.Language).Distinct().ToArray();
        var keys = wanted.Select(w => w.Key).Distinct().ToArray();
        var projects = new[] { PublicEndpoints.ArchiveId, WordProjects.LocalId };
        var hits = await db.Database.SqlQuery<Hit>($"""
            SELECT p."LanguageCode" AS "Language", limbas.fold(p."Text") AS "Key", p."UnitId" AS "UnitId"
            FROM limbas.proposals p JOIN limbas.units u ON u."Id" = p."UnitId"
            WHERE p."Status" = 'Approved' AND u."Active" AND u."ProjectId" = ANY({projects})
              AND p."LanguageCode" = ANY({languages}) AND limbas.fold(p."Text") = ANY({keys})
            ORDER BY p."CreatedAt", p."Id"
            """).ToListAsync(ct);
        foreach (var h in hits) result.TryAdd((h.Language, h.Key), h.UnitId);
        return result;
    }
}
