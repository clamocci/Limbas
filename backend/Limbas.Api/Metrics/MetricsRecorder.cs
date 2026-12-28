// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using Limbas.Api.Numbers;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Metrics;

/// <summary>Le impostazioni delle statistiche (`Metrics:*`). Si leggono quando servono.</summary>
public sealed class MetricsOptions(IConfiguration config)
{
    public const string DefaultCampaigns = "condivisione,whatsapp,telegram,facebook,instagram,email,scuola,macondo-post,volantino,"
        + "volantino-cagliari,volantino-sassari,volantino-nuoro,volantino-oristano";

    /// <summary>Acceso di default; spento non si conta e non si scrive niente.</summary>
    public bool Enabled => !bool.TryParse(config["Metrics:Enabled"], out var on) || on;
    public int FlushSeconds => Math.Max(1, int.TryParse(config["Metrics:FlushSeconds"], out var s) ? s : 60);
    /// <summary>Quanti visitatori diversi in un giorno perché il testo di una ricerca si possa mostrare: mai meno di 3.</summary>
    public int SearchMinVisitors => Math.Max(3, int.TryParse(config["Metrics:SearchMinVisitors"], out var n) ? n : 3);

    public string[] Campaigns => (string.IsNullOrWhiteSpace(config["Metrics:Campaigns"]) ? DefaultCampaigns : config["Metrics:Campaigns"]!)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// I conteggi in memoria, scritti ogni tanto nel database (<see cref="FlushAsync"/>). Per non contare due volte la stessa persona nello stesso giorno
/// si tiene un'impronta: HMAC di indirizzo e browser con un codice casuale del giorno. Codice e impronte stanno solo qui, non si salvano mai
/// e spariscono quando il giorno finisce o il processo si ferma.
/// </summary>
public sealed class MetricsRecorder(TimeProvider clock, MetricsOptions options)
{
    public const string SiteScope = "sito";
    /// <summary>Valori diversi di una misura in un giorno: oltre, si sommano in «altro».</summary>
    public const int MaxKeysPerMetric = 5000;
    /// <summary>Testi cercati diversi tenuti in un giorno: oltre, la ricerca si conta senza il testo.</summary>
    public const int MaxTermsPerDay = 5000;
    /// <summary>Impronte tenute in memoria in tutto, per i visitatori e (a parte) per i testi cercati: oltre, non se ne aggiungono.</summary>
    public int MaxFingerprints { get; init; } = 200_000;
    /// <summary>Giorni tenuti in memoria quando il database non risponde: oltre, il più vecchio si perde.</summary>
    private const int MaxDays = 3;
    private const int MaxDimension = 80;

    private sealed class Day
    {
        public readonly byte[] Salt = RandomNumberGenerator.GetBytes(32);
        public readonly HashSet<ulong> Site = [];
        public readonly Dictionary<string, HashSet<ulong>> Terms = new(StringComparer.Ordinal);
        public readonly Dictionary<string, HashSet<(string, string)>> Keys = new(StringComparer.Ordinal);
        /// <summary>I visitatori già scritti da un processo precedente nello stesso giorno (null = non ancora letto).</summary>
        public int? Baseline;
        public bool Restarted;
    }

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly Dictionary<DateOnly, Day> _days = [];
    private Dictionary<(DateOnly Day, string Metric, string Dim1, string Dim2), int> _counts = [];
    private Dictionary<(DateOnly Day, string Term, bool Found, string Matched), (int Count, int Home)> _searches = [];

    private int _siteFingerprints, _termFingerprints;

    private DateOnly Today => Rome.Today(clock);

    private Day State(DateOnly day)
    {
        if (_days.TryGetValue(day, out var s)) return s;
        while (_days.Count >= MaxDays) Drop(_days.Keys.Min(), pending: true);
        return _days[day] = new Day();
    }

    /// <summary>Butta codice e impronte di un giorno (e, se non si riescono a scrivere, anche i suoi conteggi).</summary>
    private void Drop(DateOnly day, bool pending = false)
    {
        if (!_days.Remove(day, out var state)) return;
        _siteFingerprints -= state.Site.Count;
        _termFingerprints -= state.Terms.Values.Sum(t => t.Count);
        if (!pending) return;
        foreach (var key in _counts.Keys.Where(k => k.Day == day).ToList()) _counts.Remove(key);
        foreach (var key in _searches.Keys.Where(k => k.Day == day).ToList()) _searches.Remove(key);
    }

    private static string Cut(string s) => s.Length <= MaxDimension ? s : s[..MaxDimension];

    public void Count(string metric, string dim1 = "", string dim2 = "")
    {
        if (!options.Enabled) return;
        var today = Today;
        (dim1, dim2) = (Cut(dim1), Cut(dim2));
        lock (_gate)
        {
            var state = State(today);
            var seen = state.Keys.TryGetValue(metric, out var k) ? k : state.Keys[metric] = [];
            if (!seen.Contains((dim1, dim2)))
            {
                if (seen.Count >= MaxKeysPerMetric) (dim1, dim2) = (MetricsClassifier.Other, "");
                else seen.Add((dim1, dim2));
            }
            var key = (today, metric, dim1, dim2);
            _counts[key] = _counts.GetValueOrDefault(key) + 1;
        }
    }

    public static bool IsRobot(HttpContext ctx) => MetricsClassifier.IsRobot(ctx.Request.Headers.UserAgent.ToString());

    /// <summary>Una scheda o un pezzo aperto da una persona (non da un robot).</summary>
    public void View(HttpContext ctx, string metric, string dim1, string dim2 = "")
    {
        if (!IsRobot(ctx)) Count(metric, dim1, dim2);
    }

    /// <summary>Solo indirizzo (di un IPv6 la rete /64, che è di una persona o di una casa) e nome del browser: è ciò che dice l'informativa.</summary>
    private static ulong Fingerprint(Day day, HttpContext ctx) => Fingerprint(day, $"{ClientKey.Of(ctx)}|{ctx.Request.Headers.UserAgent}");

    private static ulong Fingerprint(Day day, string text)
    {
        return BitConverter.ToUInt64(HMACSHA256.HashData(day.Salt, Encoding.UTF8.GetBytes(text)), 0);
    }

    /// <summary>Segna il visitatore di oggi (l'impronta resta in memoria).</summary>
    public void Visitor(HttpContext ctx)
    {
        if (!options.Enabled) return;
        var today = Today;
        lock (_gate)
        {
            var state = State(today);
            if (_siteFingerprints < MaxFingerprints && state.Site.Add(Fingerprint(state, ctx))) _siteFingerprints++;
        }
    }

    /// <summary>Un testo cercato, già pulito (<see cref="MetricsClassifier.CleanTerm"/>).</summary>
    public void Term(HttpContext ctx, string term, bool found, string matched, bool home)
    {
        if (!options.Enabled) return;
        var today = Today;
        lock (_gate)
        {
            var state = State(today);
            if (!state.Terms.TryGetValue(term, out var who))
            {
                if (state.Terms.Count >= MaxTermsPerDay) return;
                who = state.Terms[term] = [];
            }
            if (_termFingerprints < MaxFingerprints && who.Add(Fingerprint(state, ClientKey.Of(ctx)))) _termFingerprints++;
            var key = (today, term, found, matched);
            var (count, fromHome) = _searches.GetValueOrDefault(key);
            _searches[key] = (count + 1, fromHome + (home ? 1 : 0));
        }
    }

    /// <summary>Scrive nel database ciò che c'è in memoria. Se la scrittura non riesce, i conteggi restano per il giro dopo.</summary>
    public async Task FlushAsync(LimbasDb db, CancellationToken ct = default)
    {
        await _writing.WaitAsync(ct);
        try
        {
            var today = Today;
            Dictionary<(DateOnly Day, string Metric, string Dim1, string Dim2), int> counts;
            Dictionary<(DateOnly Day, string Term, bool Found, string Matched), (int Count, int Home)> searches;
            List<(DateOnly Date, Day State, int Site)> days;
            Dictionary<(DateOnly, string), int> termVisitors = [];
            lock (_gate)
            {
                (counts, _counts) = (_counts, []);
                (searches, _searches) = (_searches, []);
                days = _days.Select(d => (d.Key, d.Value, d.Value.Site.Count)).ToList();
                foreach (var key in searches.Keys) termVisitors[(key.Day, key.Term)] = _days.TryGetValue(key.Day, out var s) && s.Terms.TryGetValue(key.Term, out var who) ? who.Count : 0;
            }
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                foreach (var (key, n) in counts)
                    await db.Database.ExecuteSqlAsync($"""
                        INSERT INTO limbas.metric_daily ("Day", "Metric", "Dim1", "Dim2", "Count") VALUES ({key.Day}, {key.Metric}, {key.Dim1}, {key.Dim2}, {n})
                        ON CONFLICT ("Day", "Metric", "Dim1", "Dim2") DO UPDATE SET "Count" = limbas.metric_daily."Count" + EXCLUDED."Count"
                        """, ct);
                foreach (var (key, n) in searches)
                {
                    var visitors = termVisitors[(key.Day, key.Term)];
                    await db.Database.ExecuteSqlAsync($"""
                        INSERT INTO limbas.search_daily ("Day", "Term", "Found", "Matched", "Count", "HomeCount", "Visitors")
                        VALUES ({key.Day}, {key.Term}, {key.Found}, {key.Matched}, {n.Count}, {n.Home}, {visitors})
                        ON CONFLICT ("Day", "Term", "Found", "Matched") DO UPDATE SET "Count" = limbas.search_daily."Count" + EXCLUDED."Count",
                            "HomeCount" = limbas.search_daily."HomeCount" + EXCLUDED."HomeCount", "Visitors" = GREATEST(limbas.search_daily."Visitors", EXCLUDED."Visitors")
                        """, ct);
                }
                foreach (var (date, state, site) in days)
                {
                    if (site == 0) continue;
                    if (state.Baseline is null)
                    {
                        // Una riga di oggi scritta prima di questo processo: il server è ripartito, e si riparte da lì.
                        var before = await db.MetricDailyVisitors.AsNoTracking().Where(v => v.Day == date && v.Scope == SiteScope)
                            .Select(v => (int?)v.Visitors).SingleOrDefaultAsync(ct);
                        (state.Baseline, state.Restarted) = (before ?? 0, before is not null);
                    }
                    var total = state.Baseline.Value + site;
                    await db.Database.ExecuteSqlAsync($"""
                        INSERT INTO limbas.metric_daily_visitors ("Day", "Scope", "Visitors", "Restarted") VALUES ({date}, {SiteScope}, {total}, {state.Restarted})
                        ON CONFLICT ("Day", "Scope") DO UPDATE SET "Visitors" = GREATEST(limbas.metric_daily_visitors."Visitors", EXCLUDED."Visitors"),
                            "Restarted" = limbas.metric_daily_visitors."Restarted" OR EXCLUDED."Restarted"
                        """, ct);
                }
                await tx.CommitAsync(ct);
            }
            catch
            {
                lock (_gate)
                {
                    foreach (var (key, n) in counts) _counts[key] = _counts.GetValueOrDefault(key) + n;
                    foreach (var (key, n) in searches)
                    {
                        var (count, home) = _searches.GetValueOrDefault(key);
                        _searches[key] = (count + n.Count, home + n.Home);
                    }
                }
                throw;
            }
            // Finito il giorno, codice e impronte si buttano.
            lock (_gate)
                foreach (var date in _days.Keys.Where(d => d < today && !_counts.Keys.Any(k => k.Day == d) && !_searches.Keys.Any(k => k.Day == d)).ToList())
                    Drop(date);
        }
        finally { _writing.Release(); }
    }
}
