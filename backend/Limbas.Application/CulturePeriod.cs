// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using Limbas.Domain;

namespace Limbas.Application;

/// <summary>
/// Le regole pure di «Cultura» che dipendono dal calendario. «In evidenza» lo decide solo il server, da qui: il giorno è quello di Roma
/// (Europe/Rome), un periodo può cavalcare l'anno (dal 12-15 al 01-06) e include tutti e due gli estremi.
/// </summary>
public static class CulturePeriod
{
    public const string TimeZoneId = "Europe/Rome";

    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);

    /// <summary>Il giorno di oggi a Roma.</summary>
    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Rome).DateTime);

    /// <summary>«MM-DD» valido (anche 02-29), altrimenti nessun giorno.</summary>
    public static (int Month, int Day)? Parse(string? value)
    {
        if (value is not { Length: 5 } || value[2] != '-') return null;
        if (!int.TryParse(value.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || !int.TryParse(value.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var day)) return null;
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2000, month)) return null;    // 2000 è bisestile: il 29 febbraio è ammesso
        return (month, day);
    }

    /// <summary>Il giorno cade nel periodo? Con `dal` dopo `al` il periodo cavalca l'anno.</summary>
    public static bool Contains(string? from, string? to, DateOnly day)
    {
        if (Parse(from) is not { } f || Parse(to) is not { } t) return false;
        var today = (day.Month, day.Day);
        return Compare(f, t) <= 0
            ? Compare(today, f) >= 0 && Compare(today, t) <= 0
            : Compare(today, f) >= 0 || Compare(today, t) <= 0;
    }

    /// <summary>Quanti giorni sono passati dall'inizio del periodo (per scegliere, fra più periodi aperti, quello cominciato più di recente).</summary>
    public static int DaysSinceStart(string from, DateOnly day)
    {
        var (month, dayOfMonth) = Parse(from)!.Value;
        var start = new DateOnly(day.Year, month, Math.Min(dayOfMonth, DateTime.DaysInMonth(day.Year, month)));
        if (start > day) start = new DateOnly(day.Year - 1, month, Math.Min(dayOfMonth, DateTime.DaysInMonth(day.Year - 1, month)));
        return day.DayNumber - start.DayNumber;
    }

    /// <summary>
    /// L'elemento in evidenza fra filastrocche, canti e ninne nanne: quello il cui periodo comprende oggi (se ce n'è più d'uno, il periodo cominciato
    /// più di recente, poi l'ultimo caricato); fuori periodo, l'ultimo caricato. `InPeriod` dice quale dei due casi.
    /// </summary>
    public static (T? Item, bool InPeriod) Featured<T>(IEnumerable<T> candidates, Func<T, string?> from, Func<T, string?> to, Func<T, DateTimeOffset> loaded, DateOnly day)
    {
        var list = candidates.ToList();
        var inside = list.Where(c => Contains(from(c), to(c), day))
            .OrderBy(c => DaysSinceStart(from(c)!, day)).ThenByDescending(loaded).ToList();
        if (inside.Count > 0) return (inside[0], true);
        return (list.OrderByDescending(loaded).FirstOrDefault(), false);
    }

    private static int Compare((int Month, int Day) a, (int Month, int Day) b) => a.Month != b.Month ? a.Month.CompareTo(b.Month) : a.Day.CompareTo(b.Day);
}
