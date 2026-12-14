// SPDX-License-Identifier: AGPL-3.0-or-later
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Persistence;

/// <summary>
/// Conta per giorno dentro il database: le righe non si caricano, si leggono solo i totali di ogni ora (UTC). Il fuso di Roma ha sempre
/// un numero intero di ore di scarto da UTC, quindi ogni ora sta intera in un giorno di Roma e i giorni tornano esatti.
/// </summary>
public static class DayCounts
{
    /// <summary>Quante righe per giorno, secondo <paramref name="dayOf"/> (il giorno di Roma di un istante); i giorni senza righe mancano.</summary>
    public static async Task<Dictionary<DateOnly, long>> ByDayAsync(IQueryable<DateTimeOffset> instants, Func<DateTimeOffset, DateOnly> dayOf, CancellationToken ct)
    {
        var hours = await instants.GroupBy(at => new { at.UtcDateTime.Year, at.UtcDateTime.Month, at.UtcDateTime.Day, at.UtcDateTime.Hour })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Day, g.Key.Hour, Count = g.LongCount() }).ToListAsync(ct);
        var days = new Dictionary<DateOnly, long>();
        foreach (var h in hours)
        {
            var day = dayOf(new DateTimeOffset(h.Year, h.Month, h.Day, h.Hour, 0, 0, TimeSpan.Zero));
            days[day] = days.GetValueOrDefault(day) + h.Count;
        }
        return days;
    }
}
