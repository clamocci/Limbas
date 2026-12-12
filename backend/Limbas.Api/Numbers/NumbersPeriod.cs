// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;

namespace Limbas.Api.Numbers;

/// <summary>
/// Il periodo di una richiesta dei «Numeri»: giorni di calendario a Roma, estremi compresi, e il periodo di pari durata subito prima
/// (per il confronto). Senza `from` e `to` sono gli ultimi 30 giorni, oggi compreso; al massimo 24 mesi di durata e mai prima del 2020-01-01.
/// Per le rotte per persona e «I tuoi numeri» l'inizio non può essere più indietro di 24 mesi da oggi.
/// </summary>
public sealed record NumbersPeriod(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo)
{
    public const int DefaultDays = 30;
    public const int MaxMonths = 24;
    public const string Invalid = "invalid_period";
    public const string TooLong = "period_too_long";
    public const string OutOfRange = "period_out_of_range";
    /// <summary>Prima di questo giorno Limbas non esisteva: date più vecchie sono un errore, mai un 500.</summary>
    public static readonly DateOnly Epoch = new(2020, 1, 1);

    /// <summary>Da quando (compreso) a quando (escluso) si leggono i dati, in istanti.</summary>
    public DateTimeOffset Start => Rome.StartOf(From);
    public DateTimeOffset End => Rome.StartOf(To.AddDays(1));
    public DateTimeOffset PreviousStart => Rome.StartOf(PreviousFrom);
    public int Days => To.DayNumber - From.DayNumber + 1;

    public bool Contains(DateTimeOffset at) => at >= Start && at < End;
    public bool ContainsPrevious(DateTimeOffset at) => at >= PreviousStart && at < Start;

    /// <summary>
    /// Torna il periodo, o il codice dell'errore (400). Un `to` nel futuro vale oggi. Con <paramref name="perPerson"/> (numeri di una persona)
    /// l'inizio non può essere prima di oggi meno 24 mesi (`period_out_of_range`).
    /// </summary>
    public static (NumbersPeriod? Period, string? Error) Parse(string? from, string? to, TimeProvider clock, bool perPerson = false)
    {
        var today = Rome.Today(clock);
        DateOnly? f = null, t = null;
        if (!string.IsNullOrWhiteSpace(from))
        {
            if (!DateOnly.TryParseExact(from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x)) return (null, Invalid);
            f = x;
        }
        if (!string.IsNullOrWhiteSpace(to))
        {
            if (!DateOnly.TryParseExact(to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x)) return (null, Invalid);
            t = x;
        }
        var end = t ?? today;
        if (end > today) end = today;
        if (end < Epoch) return (null, Invalid);
        var start = f ?? end.AddDays(1 - DefaultDays);
        if (start > end || start < Epoch) return (null, Invalid);
        if (perPerson && start < today.AddMonths(-MaxMonths)) return (null, OutOfRange);
        if (end >= start.AddMonths(MaxMonths)) return (null, TooLong);
        var days = end.DayNumber - start.DayNumber + 1;
        return (new NumbersPeriod(start, end, start.AddDays(-days), start.AddDays(-1)), null);
    }
}

/// <summary>I giorni e le settimane di Limbas sono quelli di Roma.</summary>
public static class Rome
{
    private static readonly TimeZoneInfo Zone = Find();

    /// <summary>Vero se il fuso di Roma manca nel sistema e i giorni si contano in UTC (giorni sbagliati di una o due ore).</summary>
    public static bool FellBackToUtc { get; private set; }

    private static TimeZoneInfo Find()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome"); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { FellBackToUtc = true; return TimeZoneInfo.Utc; }
    }

    /// <summary>All'avvio: se `Europe/Rome` manca lo dice, perché i giorni dei «Numeri» sarebbero quelli di UTC.</summary>
    public static void WarnIfFallback(ILogger logger)
    {
        _ = Zone;
        if (FellBackToUtc) logger.LogWarning("Il fuso Europe/Rome non c'è nel sistema: i giorni e le settimane dei Numeri si contano in UTC (installare tzdata)");
    }

    public static DateOnly DayOf(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, Zone).DateTime);
    public static DateOnly Today(TimeProvider clock) => DayOf(clock.GetUtcNow());

    public static DateTimeOffset StartOf(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone), TimeSpan.Zero);
    }

    /// <summary>Il lunedì della settimana del giorno.</summary>
    public static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}

public static class Stats
{
    /// <summary>Percentile con interpolazione lineare (come `percentile_cont` di PostgreSQL); <paramref name="sorted"/> è ordinata.</summary>
    public static double? Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return null;
        var rank = p * (sorted.Count - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    public static (long? Median, long? P90) MedianAndP90(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return (Round(Percentile(sorted, 0.5)), Round(Percentile(sorted, 0.9)));
    }

    public static long? Round(double? v) => v is { } x ? (long)Math.Round(x, MidpointRounding.AwayFromZero) : null;

    public static double? ChangePercent(long current, long previous) => previous == 0 ? null : Math.Round((current - previous) * 100.0 / previous, 1);
}

/// <summary>Un conteggio con quello del periodo prima; <see cref="ChangePercent"/> è nullo se prima era zero.</summary>
public sealed record Counted(long Value, long Previous)
{
    public double? ChangePercent => Stats.ChangePercent(Value, Previous);
}

/// <summary>Un valore calcolato (mediana, 90° percentile) con quello del periodo prima; nullo se non c'è niente da misurare.</summary>
public sealed record Measure(long? Value, long? Previous);

public sealed record TypeCount(string Type, long Value, long Previous);

public sealed record PeriodDto(string From, string To, int Days, string PreviousFrom, string PreviousTo)
{
    public static PeriodDto Of(NumbersPeriod p) => new(Day(p.From), Day(p.To), p.Days, Day(p.PreviousFrom), Day(p.PreviousTo));
    public static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
