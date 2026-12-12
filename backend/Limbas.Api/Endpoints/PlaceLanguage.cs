// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;

namespace Limbas.Api.Endpoints;

/// <summary>Paese e lingua devono combaciare: l'unico errore, dato da ogni scrittura che porta un comune.</summary>
internal static class PlaceLanguage
{
    /// <summary>
    /// Null se va bene: paese vuoto, non dell'elenco, comune senza lingua, o lingua fra quelle ammesse.
    /// Altrimenti il 422 `place_language_mismatch` con il nome del comune, la lingua principale e quelle ammesse.
    /// </summary>
    public static IResult? Mismatch(string? place, string language)
    {
        var accepted = Comuni.AcceptedLanguages(place);
        if (accepted.Count == 0 || accepted.Contains(language)) return null;
        return Results.Json(new { error = "place_language_mismatch", place = Comuni.Find(place)!.Name, expected = accepted[0], language, accepted }, statusCode: 422);
    }
}
