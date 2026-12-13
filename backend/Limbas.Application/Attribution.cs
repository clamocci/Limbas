// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;

namespace Limbas.Application;

/// <summary>Una voce originale: il nome della fonte, come nel file importato, e il suo indirizzo.</summary>
public record CreditSource(string Name, string? Url);

/// <summary>
/// L'attribuzione di una forma importata: esce con la forma ovunque, anche nell'API pubblica.
/// `Reviewed` è vero solo se un curatore l'ha corretta.
/// </summary>
public record Credit(string License, IReadOnlyList<CreditSource> Sources, bool Reviewed)
{
    /// <summary>Più fonti per la stessa forma stanno nella stessa cella, separate così.</summary>
    public const string Separator = " | ";

    /// <summary>Null per le forme senza licenza propria (scritte dalle persone).</summary>
    public static Credit? Of(string? license, string? source, string? url, Guid? curatorId)
    {
        if (license is null) return null;
        var names = (source ?? "").Split(Separator, StringSplitOptions.RemoveEmptyEntries);
        var urls = url?.Split(Separator, StringSplitOptions.RemoveEmptyEntries) ?? [];
        return new Credit(license, names.Select((n, i) => new CreditSource(n, i < urls.Length ? urls[i] : null)).ToList(), curatorId != null || license == FormLicenses.Reserved);
    }
}
