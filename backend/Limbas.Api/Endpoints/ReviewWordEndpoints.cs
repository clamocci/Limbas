// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Ciò che la revisione fa in più per le parole aggiunte da una persona («Aggiungi una parola»): cosa vuol dire, la parola italiana corretta,
/// l'unione a una parola che c'è già. Se una parola resta accesa lo decide il database (trigger sulle proposte), non questi percorsi.
/// </summary>
public static partial class ReviewEndpoints
{
    /// <summary>Cosa vuol dire, per proposta (solo quelle che lo dicono).</summary>
    private static async Task<Dictionary<Guid, string>> WordMeanings(LimbasDb db, List<Guid> proposalIds, CancellationToken ct) =>
        await db.WordDetails.AsNoTracking().Where(d => proposalIds.Contains(d.ProposalId)).ToDictionaryAsync(d => d.ProposalId, d => d.Meaning, ct);

    private static IResult Unprocessable(string field) => Results.Json(new { error = "invalid_text", errors = new[] { field } }, statusCode: 422);

    /// <summary>
    /// Le correzioni del curatore a una parola aggiunta da una persona: `italian` (la parola italiana, finché non è già accesa o con lo stesso significato scritto altrove)
    /// e `meaning`. Cambia l'unità (tracciata) e restituisce il nuovo significato; i percorsi che creano righe nuove lo ricopiano.
    /// La parola italiana è di tutte le lingue: un curatore la cambia solo se nessun'altra lingua ha già qualcosa su quell'unità (proposte non ritirate),
    /// altrimenti 403 `italian_is_admin_only` e la correzione la fa l'amministratore.
    /// </summary>
    private static async Task<(string? Meaning, IResult? Refused)> WordEdits(LimbasDb db, Unit unit, string slug, string? italian, string? meaning, User user, string languageCode, CancellationToken ct)
    {
        if (slug == PhraseProjects.Sayings || (italian is null && meaning is null)) return (null, null);
        if (!unit.AddedByPeople) return (null, Results.Json(new { error = "not_added" }, statusCode: 422));
        string? newMeaning = null;
        if (meaning is not null)
        {
            newMeaning = TextRules.Normalize(meaning.Trim());
            if (!PhraseEndpoints.Fits(newMeaning, WordProjects.MeaningMax)) return (null, Unprocessable("meaning"));
        }
        if (italian is not null)
        {
            if (slug != PublicEndpoints.ArchiveSlug) return (null, Results.Json(new { error = "not_added" }, statusCode: 422));
            var lower = TextRules.Normalize(italian.Trim()).ToLowerInvariant();
            if (!TextRules.CheckWord("", lower).Ok) return (null, Unprocessable("italian"));
            if (lower != unit.Text)
            {
                // La riga dell'unità si blocca prima del controllo sulle altre lingue: una proposta che arriva nello stesso momento aspetta (nella stessa transazione è un no-op).
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {unit.Id} FOR UPDATE", ct);
                if (!user.IsAdmin && await db.Proposals.AnyAsync(p => p.UnitId == unit.Id && p.LanguageCode != languageCode
                        && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved), ct))
                    return (null, Results.Json(new { error = "italian_is_admin_only" }, statusCode: 403));
                if (await db.Units.AnyAsync(u => u.ProjectId == unit.ProjectId && u.Context == unit.Context && u.Text == lower && u.Id != unit.Id, ct))
                    return (null, Results.Json(new { error = "unit_exists" }, statusCode: 409));       // c'è già: la si unisce con «Uniscila a un'altra parola»
                unit.Text = lower;
            }
        }
        return (newMeaning, null);
    }

    /// <summary>Il significato di una proposta, scritto o cambiato.</summary>
    private static async Task SetMeaning(LimbasDb db, Guid proposalId, string meaning, CancellationToken ct)
    {
        var detail = await db.WordDetails.SingleOrDefaultAsync(d => d.ProposalId == proposalId, ct);
        if (detail is null) db.WordDetails.Add(new WordDetail { ProposalId = proposalId, Meaning = meaning });
        else detail.Meaning = meaning;
    }

    /// <summary>La riga nuova di una correzione porta il significato della vecchia (o quello nuovo).</summary>
    private static async Task CopyMeaning(LimbasDb db, Guid from, Guid to, string? replacement, CancellationToken ct)
    {
        var meaning = replacement ?? (await db.WordDetails.AsNoTracking().SingleOrDefaultAsync(d => d.ProposalId == from, ct))?.Meaning;
        if (meaning is not null) db.WordDetails.Add(new WordDetail { ProposalId = to, Meaning = meaning });
    }
}
