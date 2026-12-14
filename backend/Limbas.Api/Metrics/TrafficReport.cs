// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;
using Limbas.Api.Endpoints;
using Limbas.Api.Numbers;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Metrics;

/// <summary>
/// Le letture delle statistiche per chi amministra. Le soglie si applicano qui: un testo cercato esce solo se in un giorno l'hanno cercato
/// abbastanza persone, le voci rare di lingue del browser e campagne si sommano.
/// </summary>
public static class TrafficReport
{
    public const int RareBelow = 5;
    public const int TopWords = 20;
    public const int Top = 10;
    public const int TopNotFound = 50;
    public const int TopFound = 20;
    public const int TopRoutes = 20;
    public const int TopPerSection = 5;
    /// <summary>Le rotte che la scheda «Il sito» mostra sempre: i modelli registrati dal middleware.</summary>
    public static readonly string[] MainRoutes = ["/v1/search", "/v1/word", "/v1/voices/{id:guid}/audio"];

    private static readonly string[] CardMetrics = ["scheda_parola", "scheda_modo", "scheda_frase", "pezzo_cultura", "autore_cultura"];

    public sealed record Head(bool Enabled, string? CountingSince, PeriodDto Period);
    public sealed record PageCount(string Page, long Count);
    public sealed record SourceCount(string Source, long Count, double Share);
    public sealed record NameCount(string Name, long Count);
    public sealed record DeviceCount(string Device, long Count, double Share);
    public sealed record LanguageShare(string Language, long Count, double Share);
    public sealed record KindCount(string Type, long Count);
    public sealed record DayPoint(string Day, long Visits, long Visitors, bool Restarted);
    /// <summary><paramref name="PreviousAverage"/>: le persone al giorno del periodo di pari lunghezza prima (0 se allora non si contava).</summary>
    public sealed record VisitorsPerDay(long Average, long Max, string? MaxDay, long PreviousAverage);
    public sealed record Visits(bool Enabled, string? CountingSince, PeriodDto Period,
        [property: System.Text.Json.Serialization.JsonPropertyName("visits")] Counted Total, VisitorsPerDay VisitorsPerDay, Counted Searches,
        double SearchesNotFoundShare, Counted CardsOpened, List<KindCount> CardsByType, Counted Submitted, long Approved, List<DayPoint> Daily, List<PageCount> Pages,
        List<SourceCount> Sources, List<NameCount> Campaigns, List<DeviceCount> Devices, List<LanguageShare> BrowserLanguages, List<KindCount> Shares);

    public sealed record NotFoundTerm(string Term, long Visitors, long Searches, string MostlyFrom, bool Listed);
    public sealed record FoundTerm(string Term, long Visitors, long Searches, string[] Languages);
    public sealed record MatchedCount(string Matched, long Count);
    public sealed record SearchDay(string Day, long Searches, long NotFound);
    public sealed record Searches(bool Enabled, string? CountingSince, PeriodDto Period, int MinVisitors, Counted Total, long Found, long NotFound,
        List<NotFoundTerm> NotFoundTerms, long OtherNotFoundSearches, List<FoundTerm> FoundTerms, List<MatchedCount> ByMatched, List<SearchDay> Daily);

    public sealed record SectionCount(string Section, long Count, double Share);
    public sealed record WordCount(string Text, bool Local, long Count, string[] Languages);
    public sealed record SayingCount(Guid Id, string Kind, string Text, string Language, long Count);
    public sealed record DailyCount(Guid Id, string Text, long Count);
    public sealed record CultureCount(string Id, string Title, string Kind, long Count);
    public sealed record AuthorCount(Guid Id, string Name, long Count);
    public sealed record CodeCount(string Code, long Count);
    public sealed record OtherPlaces(int Places, long Count);
    public sealed record ListenLanguage(string Code, long Count, List<NameCount> Places);
    public sealed record Listens(long Total, List<ListenLanguage> ByLanguage);
    public sealed record SectionTop(string Section, List<CultureCount> Items);
    public sealed record Consultation(bool Enabled, string? CountingSince, PeriodDto Period, List<SectionCount> Sections, List<WordCount> Words,
        List<SayingCount> Sayings, List<DailyCount> Daily, List<CultureCount> Culture, List<SectionTop> CultureBySection, List<AuthorCount> Authors, List<CodeCount> Languages,
        List<NameCount> Places, OtherPlaces OtherPlaces, Listens Listens);

    public sealed record FunnelRow(string Type, long Opened, long Submitted, long Approved, long Failed);
    public sealed record Contributions(bool Enabled, string? CountingSince, PeriodDto Period, Counted Opened, Counted Submitted, long Approved,
        List<FunnelRow> Types, long RegistrationFormOpened);

    public sealed record Rejected(string Policy, long Count);
    public sealed record RouteRow(string Route, long Requests, long Errors4xx, long Errors5xx, long Slow);
    /// <summary>`Main`: le tre rotte che si leggono di continuo (ricerca, scheda di una parola, ascolto), sempre presenti anche senza errori.</summary>
    public sealed record Technical(bool Enabled, string? CountingSince, PeriodDto Period, List<Rejected> Rejected429, List<RouteRow> Routes, List<RouteRow> Main);

    public static async Task<Head> HeadAsync(LimbasDb db, NumbersPeriod period, bool enabled, CancellationToken ct)
    {
        var first = await db.MetricDaily.AsNoTracking().Select(m => (DateOnly?)m.Day).MinAsync(ct);
        return new Head(enabled, first is { } d ? PeriodDto.Day(d) : null, PeriodDto.Of(period));
    }

    /// <summary>Le righe di un periodo sommate per misura e dimensioni.</summary>
    private sealed record Sum(string Metric, string Dim1, string Dim2, long Count);

    private static Task<List<Sum>> SumsAsync(LimbasDb db, DateOnly from, DateOnly to, string[] metrics, CancellationToken ct) =>
        db.MetricDaily.AsNoTracking().Where(m => m.Day >= from && m.Day <= to && metrics.Contains(m.Metric))
            .GroupBy(m => new { m.Metric, m.Dim1, m.Dim2 })
            .Select(g => new Sum(g.Key.Metric, g.Key.Dim1, g.Key.Dim2, g.Sum(m => (long)m.Count))).ToListAsync(ct);

    private static List<(string Key, long Count)> By(IEnumerable<Sum> rows, Func<Sum, string> key) =>
        rows.GroupBy(key).Select(g => (g.Key, Count: g.Sum(r => r.Count))).OrderByDescending(x => x.Count).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();

    private static double Share(long part, long total) => total == 0 ? 0 : Math.Round(part * 100.0 / total, 1);

    /// <summary>Le voci sotto la soglia finiscono in una sola, <paramref name="rest"/>, in fondo.</summary>
    private static List<(string Key, long Count)> Folded(List<(string Key, long Count)> rows, string rest)
    {
        var kept = rows.Where(r => r.Count >= RareBelow && r.Key != rest).ToList();
        var other = rows.Sum(r => r.Count) - kept.Sum(r => r.Count);
        if (other > 0) kept.Add((rest, other));
        return kept;
    }

    private static Counted Compare(List<Sum> now, List<Sum> before, Func<Sum, bool> which) =>
        new(now.Where(which).Sum(r => r.Count), before.Where(which).Sum(r => r.Count));

    public static async Task<Visits> VisitsAsync(LimbasDb db, NumbersPeriod period, Head head, DateOnly today, CancellationToken ct)
    {
        string[] metrics = ["visita", "ricerca", "provenienza", "campagna", "dispositivo", "lingua_browser", "condividi", "invio", "filtro_comune", "ascolto", .. CardMetrics];
        var now = await SumsAsync(db, period.From, period.To, metrics, ct);
        var before = await SumsAsync(db, period.PreviousFrom, period.PreviousTo, ["visita", "ricerca", "invio", .. CardMetrics], ct);

        var visitsByDay = await db.MetricDaily.AsNoTracking().Where(m => m.Day >= period.From && m.Day <= period.To && m.Metric == "visita")
            .GroupBy(m => m.Day).Select(g => new { g.Key, Count = g.Sum(m => (long)m.Count) }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var visitors = await db.MetricDailyVisitors.AsNoTracking()
            .Where(v => v.Day >= period.From && v.Day <= period.To && v.Scope == MetricsRecorder.SiteScope).ToDictionaryAsync(v => v.Day, ct);
        var daily = new List<DayPoint>();
        for (var d = period.From; d <= period.To; d = d.AddDays(1))
            daily.Add(new DayPoint(PeriodDto.Day(d), visitsByDay.GetValueOrDefault(d), visitors.GetValueOrDefault(d)?.Visitors ?? 0, visitors.GetValueOrDefault(d)?.Restarted ?? false));

        // La media è sui giorni interi in cui si contava, non su quelli di prima né su oggi, che è a metà: il confronto col periodo prima toglie
        // lo stesso giorno (l'ultimo) anche da lì, così le due finestre sono della stessa lunghezza e allineate.
        var trim = period.To >= today;
        var lastDay = PeriodDto.Day(trim ? period.To.AddDays(-1) : period.To);
        var counted = head.CountingSince is { } since ? daily.Where(d => string.CompareOrdinal(d.Day, since) >= 0 && string.CompareOrdinal(d.Day, lastDay) <= 0).ToList() : [];
        var best = counted.OrderByDescending(d => d.Visitors).ThenBy(d => d.Day, StringComparer.Ordinal).FirstOrDefault();
        var perDay = new VisitorsPerDay(counted.Count == 0 ? 0 : (long)Math.Round(counted.Average(d => d.Visitors), MidpointRounding.AwayFromZero),
            best?.Visitors ?? 0, best is { Visitors: > 0 } ? best.Day : null, await PreviousAverageAsync(db, period, head, trim, ct));

        var searches = Compare(now, before, r => r.Metric == "ricerca");
        var notFound = now.Where(r => r.Metric == "ricerca" && r.Dim2 == "vuota").Sum(r => r.Count);
        var approved = (await ApprovedAsync(db, period, ct)).Values.Sum();
        List<(string Key, long Count)> Of(string metric) => By(now.Where(r => r.Metric == metric), r => r.Dim1);
        var sources = Of("provenienza");
        var devices = Of("dispositivo");
        var languages = Folded(Of("lingua_browser"), MetricsClassifier.Other);

        return new Visits(head.Enabled, head.CountingSince, head.Period, Compare(now, before, r => r.Metric == "visita"), perDay, searches,
            Share(notFound, searches.Value), Compare(now, before, r => CardMetrics.Contains(r.Metric)), await CardsByTypeAsync(db, period, now, ct),
            Compare(now, before, r => r.Metric == "invio" && r.Dim2 == "ok"), approved, daily,
            Of("visita").Select(x => new PageCount(x.Key, x.Count)).ToList(),
            sources.Select(x => new SourceCount(x.Key, x.Count, Share(x.Count, sources.Sum(y => y.Count)))).ToList(),
            Folded(Of("campagna"), "altra").Select(x => new NameCount(x.Key, x.Count)).ToList(),
            devices.Select(x => new DeviceCount(x.Key, x.Count, Share(x.Count, devices.Sum(y => y.Count)))).ToList(),
            languages.Select(x => new LanguageShare(x.Key, x.Count, Share(x.Count, languages.Sum(y => y.Count)))).ToList(),
            Of("condividi").Select(x => new KindCount(x.Key, x.Count)).ToList());
    }

    /// <summary>Le persone al giorno del periodo prima, sui soli giorni in cui si contava (aggregato dal database).</summary>
    private static async Task<long> PreviousAverageAsync(LimbasDb db, NumbersPeriod period, Head head, bool trimLastDay, CancellationToken ct)
    {
        var first = head.CountingSince is { } since && DateOnly.TryParseExact(since, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? (d > period.PreviousFrom ? d : period.PreviousFrom) : (DateOnly?)null;
        var to = trimLastDay ? period.PreviousTo.AddDays(-1) : period.PreviousTo;
        if (first is not { } from || from > to) return 0;
        var sum = await db.MetricDailyVisitors.AsNoTracking()
            .Where(v => v.Day >= from && v.Day <= to && v.Scope == MetricsRecorder.SiteScope).SumAsync(v => (long?)v.Visitors, ct) ?? 0;
        var days = to.DayNumber - from.DayNumber + 1;
        return (long)Math.Round(sum / (double)days, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Quante volte è stato aperto ciascun tipo di scheda. Parole, modi di dire e frasi vengono dalle misure della scheda; i pezzi di Cultura si dividono per tipo
    /// (la riga porta il tipo); autori, paesi dell'Atlante (filtro per comune) e ascolti dalle loro misure.
    /// </summary>
    private static async Task<List<KindCount>> CardsByTypeAsync(LimbasDb db, NumbersPeriod period, List<Sum> now, CancellationToken ct)
    {
        long Of(string metric) => now.Where(r => r.Metric == metric).Sum(r => r.Count);
        var byKind = await db.MetricDaily.AsNoTracking().Where(m => m.Day >= period.From && m.Day <= period.To && m.Metric == "pezzo_cultura")
            .GroupBy(m => m.Dim2).Select(g => new { Kind = g.Key, Count = g.Sum(m => (long)m.Count) }).ToListAsync(ct);
        long Section(string section) => byKind.Where(k => CultureSections.KindsOf(section)!.Contains(k.Kind)).Sum(k => k.Count);
        return
        [
            new("parole", Of("scheda_parola")), new("modi", Of("scheda_modo")), new("frasi", Of("scheda_frase")),
            new("poesie", Section(CultureSections.Poems)), new("filastrocche", Section(CultureSections.Rhymes)),
            new("indovinelli", Section(CultureSections.Riddles)), new("curiosita", Section(CultureSections.Curiosities)),
            new("autori", Of("autore_cultura")), new("paesi", now.Where(r => r.Metric == "filtro_comune").Sum(r => r.Count)), new("ascolti", Of("ascolto")),
        ];
    }

    public static async Task<Searches> SearchesAsync(LimbasDb db, IMemoryCache cache, IConfiguration config, NumbersPeriod period, Head head, int min, CancellationToken ct)
    {
        var now = await SumsAsync(db, period.From, period.To, ["ricerca"], ct);
        var before = await SumsAsync(db, period.PreviousFrom, period.PreviousTo, ["ricerca"], ct);
        var rows = await db.SearchDaily.AsNoTracking().Where(s => s.Day >= period.From && s.Day <= period.To).ToListAsync(ct);
        // I visitatori di un testo sono del giorno, non della riga. Il testo esce se almeno un giorno supera la soglia.
        var perDay = rows.GroupBy(r => (r.Term, r.Day)).ToDictionary(g => g.Key, g => g.Max(r => r.Visitors));
        var shown = perDay.Where(d => d.Value >= min).Select(d => d.Key.Term).ToHashSet(StringComparer.Ordinal);
        var lookup = await PublicEndpoints.TermLookup(db, cache, config, ct);

        List<(string Term, long Visitors, long Searches, long Home)> Terms(bool found, int take) => rows.Where(r => r.Found == found && shown.Contains(r.Term))
            .GroupBy(r => r.Term)
            .Select(g => (g.Key, Visitors: g.Select(r => r.Day).Distinct().Sum(d => (long)perDay[(g.Key, d)]), Searches: g.Sum(r => (long)r.Count), Home: g.Sum(r => (long)r.HomeCount)))
            .OrderByDescending(t => t.Visitors).ThenByDescending(t => t.Searches).ThenBy(t => t.Key, StringComparer.Ordinal).Take(take).ToList();

        var missing = Terms(false, TopNotFound).Select(t => new NotFoundTerm(t.Term, t.Visitors, t.Searches, t.Home * 2 >= t.Searches ? "home" : "archivio", lookup(t.Term).Listed)).ToList();
        var total = Compare(now, before, _ => true);
        var notFound = now.Where(r => r.Dim2 == "vuota").Sum(r => r.Count);
        return new Searches(head.Enabled, head.CountingSince, head.Period, min, total, now.Where(r => r.Dim2 == "trovato").Sum(r => r.Count), notFound,
            missing, Math.Max(0, notFound - missing.Sum(t => t.Searches)),
            Terms(true, TopFound).Select(t => new FoundTerm(t.Term, t.Visitors, t.Searches, lookup(t.Term).Languages)).ToList(),
            rows.Where(r => r.Found).GroupBy(r => r.Matched).Select(g => new MatchedCount(g.Key, g.Sum(r => (long)r.Count)))
                .OrderByDescending(m => m.Count).ThenBy(m => m.Matched, StringComparer.Ordinal).ToList(),
            await SearchDaysAsync(db, period, ct));
    }

    /// <summary>Ricerche e ricerche senza risultato per ogni giorno del periodo (zeri compresi), dalle misure giornaliere.</summary>
    private static async Task<List<SearchDay>> SearchDaysAsync(LimbasDb db, NumbersPeriod period, CancellationToken ct)
    {
        var rows = await db.MetricDaily.AsNoTracking().Where(m => m.Day >= period.From && m.Day <= period.To && m.Metric == "ricerca")
            .GroupBy(m => new { m.Day, m.Dim2 }).Select(g => new { g.Key.Day, g.Key.Dim2, Count = g.Sum(m => (long)m.Count) }).ToListAsync(ct);
        var days = new List<SearchDay>();
        for (var d = period.From; d <= period.To; d = d.AddDays(1))
            days.Add(new SearchDay(PeriodDto.Day(d), rows.Where(r => r.Day == d).Sum(r => r.Count), rows.Where(r => r.Day == d && r.Dim2 == "vuota").Sum(r => r.Count)));
        return days;
    }

    public static async Task<Consultation> ConsultationAsync(LimbasDb db, IMemoryCache cache, IConfiguration config, NumbersPeriod period, Head head, CancellationToken ct)
    {
        string[] metrics = ["visita", "ascolto", "filtro_lingua", "filtro_comune", .. CardMetrics];
        var now = await SumsAsync(db, period.From, period.To, metrics, ct);
        IEnumerable<Sum> Rows(string metric) => now.Where(r => r.Metric == metric);

        var sectionPages = new (string Section, string[] Pages)[]
        {
            ("parole", ["parole", "parola", "archivio"]), ("frasi", ["frasi", "frase", "modo"]), ("atlante", ["atlante"]),
            ("cultura", ["cultura", "cultura-sezione", "cultura-pezzo", "cultura-autore"]),
        };
        var sections = sectionPages.Select(s => (s.Section, Count: Rows("visita").Where(r => s.Pages.Contains(r.Dim1)).Sum(r => r.Count))).ToList();
        var sectionTotal = sections.Sum(s => s.Count);

        // Testi, titoli e nomi si leggono oggi: ciò che non è più pubblicato non compare.
        var words = new List<WordCount>();
        var wordRows = Rows("scheda_parola").OrderByDescending(r => r.Count).ThenBy(r => r.Dim1, StringComparer.Ordinal).Take(TopWords * 2).ToList();
        var texts = wordRows.Select(r => r.Dim1).ToList();
        var units = await (from u in db.Units.AsNoTracking()
                           join p in db.Proposals on u.Id equals p.UnitId into forms
                           from p in forms.Where(p => p.Status == ProposalStatus.Approved).DefaultIfEmpty()
                           where texts.Contains(u.Text) && u.Active && (u.ProjectId == PublicEndpoints.ArchiveId || u.ProjectId == WordProjects.LocalId)
                           select new { u.Text, Local = u.ProjectId == WordProjects.LocalId, Language = p == null ? null : p.LanguageCode }).ToListAsync(ct);
        foreach (var r in wordRows)
        {
            var local = r.Dim2 == "locale";
            var mine = units.Where(u => u.Text == r.Dim1 && u.Local == local).ToList();
            if (mine.Count > 0 && words.Count < TopWords)
                words.Add(new WordCount(r.Dim1, local, r.Count, MetricsClassifier.Languages.Where(l => mine.Any(u => u.Language == l)).ToArray()));
        }

        var phrases = await PhraseEndpoints.All(db, cache, config, ct);
        List<(Guid Id, long Count)> Ids(string metric) => Rows(metric).Where(r => Guid.TryParse(r.Dim1, out _))
            .Select(r => (Guid.Parse(r.Dim1), r.Count)).OrderByDescending(x => x.Count).ThenBy(x => x.Item1).ToList();
        var sayings = Ids("scheda_modo").Select(x => (Saying: phrases.Sayings.FirstOrDefault(s => s.Id == x.Id), x.Count)).Where(x => x.Saying is not null).Take(Top)
            .Select(x => new SayingCount(x.Saying!.Id, x.Saying.Kind, x.Saying.Text, x.Saying.Language, x.Count)).ToList();
        var daily = Ids("scheda_frase").Select(x => (Phrase: phrases.Daily.FirstOrDefault(p => p.Id == x.Id), x.Count)).Where(x => x.Phrase is not null).Take(Top)
            .Select(x => new DailyCount(x.Phrase!.Id, x.Phrase.Italian, x.Count)).ToList();

        var pieceRows = Rows("pezzo_cultura").OrderByDescending(r => r.Count).ThenBy(r => r.Dim1, StringComparer.Ordinal).ToList();
        var pieceIds = pieceRows.Select(r => r.Dim1).ToList();
        var pieces = await db.CultureItems.AsNoTracking().Where(i => pieceIds.Contains(i.Id) && i.Active && i.Status == CultureStatus.Approved)
            .Select(i => new { i.Id, i.Title, i.Kind }).ToDictionaryAsync(i => i.Id, ct);
        var culture = pieceRows.Where(r => pieces.ContainsKey(r.Dim1)).Take(Top).Select(r => new CultureCount(r.Dim1, pieces[r.Dim1].Title, pieces[r.Dim1].Kind, r.Count)).ToList();

        var cultureBySection = new List<SectionTop>();
        foreach (var section in CultureSections.All)
        {
            var kinds = CultureSections.KindsOf(section)!;
            var top = await (from m in db.MetricDaily.AsNoTracking()
                             where m.Day >= period.From && m.Day <= period.To && m.Metric == "pezzo_cultura"
                             join i in db.CultureItems.AsNoTracking() on m.Dim1 equals i.Id
                             where i.Active && i.Status == CultureStatus.Approved && kinds.Contains(i.Kind)
                             group m by new { i.Id, i.Title, i.Kind } into g
                             orderby g.Sum(x => (long)x.Count) descending, g.Key.Id
                             select new CultureCount(g.Key.Id, g.Key.Title, g.Key.Kind, g.Sum(x => (long)x.Count))).Take(TopPerSection).ToListAsync(ct);
            cultureBySection.Add(new SectionTop(section, top));
        }

        var authors = new List<AuthorCount>();
        foreach (var (id, count) in Ids("autore_cultura").Take(Top * 2))
            if (authors.Count < Top && await CultureQueries.Author(db, id, ct) is { } a) authors.Add(new AuthorCount(id, a.Name, count));

        var languageFilters = Rows("filtro_lingua").Select(r => (Code: r.Dim1, r.Count)).ToList();
        var matched = await db.SearchDaily.AsNoTracking().Where(s => s.Day >= period.From && s.Day <= period.To && s.Found)
            .GroupBy(s => s.Matched).Select(g => new { g.Key, Count = g.Sum(s => (long)s.Count) }).ToListAsync(ct);
        var languages = MetricsClassifier.Languages
            .Select(l => new CodeCount(l, languageFilters.Where(f => f.Code == l).Sum(f => f.Count) + matched.Where(m => m.Key == l).Sum(m => m.Count)))
            .Where(c => c.Count > 0).OrderByDescending(c => c.Count).ToList();

        var places = By(Rows("filtro_comune"), r => r.Dim1);
        var others = places.Skip(Top).ToList();

        var listens = By(Rows("ascolto"), r => r.Dim1).Select(l => new ListenLanguage(l.Key, l.Count,
            By(Rows("ascolto").Where(r => r.Dim1 == l.Key && r.Dim2 != ""), r => r.Dim2).Take(Top).Select(p => new NameCount(p.Key, p.Count)).ToList())).ToList();

        return new Consultation(head.Enabled, head.CountingSince, head.Period,
            sections.Select(s => new SectionCount(s.Section, s.Count, Share(s.Count, sectionTotal))).ToList(), words, sayings, daily, culture, cultureBySection, authors, languages,
            places.Take(Top).Select(p => new NameCount(p.Key, p.Count)).ToList(), new OtherPlaces(others.Count, others.Sum(p => p.Count)),
            new Listens(listens.Sum(l => l.Count), listens));
    }

    /// <summary>Le righe dell'imbuto: per ognuna i moduli che la aprono.</summary>
    private static readonly (string Type, string[] Forms)[] Funnel =
    [
        ("parole", ["traduci", "frase", "corso"]), ("parola", ["parola"]), ("detti", ["modo"]),
        ("cultura", ["poesia", "filastrocca", "indovinello"]), ("voci", ["voce"]),
    ];

    /// <summary>
    /// Le approvazioni del periodo per riga dell'imbuto: il totale è sempre la somma delle righe. Le voci si contano dalle registrazioni
    /// (letture delle poesie comprese), quindi la decisione «voce aggiunta» non si conta anche fra i testi.
    /// </summary>
    private static async Task<Dictionary<string, long>> ApprovedAsync(LimbasDb db, NumbersPeriod period, CancellationToken ct)
    {
        var decisions = (await StaffDecisions.LoadAsync(db, period.Start, period.End, null, ct)).Decisions.Where(d => d.IsApproval && !d.VoiceAdded).ToList();
        var proposalIds = decisions.Where(d => d.ProposalId != null).Select(d => d.ProposalId!.Value).Distinct().ToList();
        var units = await (from p in db.Proposals.AsNoTracking()
                           join u in db.Units.AsNoTracking() on p.UnitId equals u.Id
                           where proposalIds.Contains(p.Id)
                           select new { p.Id, u.ProjectId, u.AddedByPeople }).ToDictionaryAsync(x => x.Id, ct);
        string RowOf(StaffDecision d)
        {
            if (d.Type == DecisionTypes.Culture) return "cultura";
            if (d.ProposalId is not { } id || !units.TryGetValue(id, out var unit)) return "parole";
            return unit.ProjectId == PhraseProjects.SayingsId ? "detti" : unit.AddedByPeople ? "parola" : "parole";
        }
        var approved = decisions.GroupBy(RowOf).ToDictionary(g => g.Key, g => (long)g.Count());
        var (start, end) = (period.Start, period.End);
        approved["voci"] = await db.Recordings.AsNoTracking().CountAsync(r => r.Status == RecordingStatus.Approved && r.DecidedAt >= start && r.DecidedAt < end, ct)
            + await db.CultureReadings.AsNoTracking().CountAsync(r => r.Status == RecordingStatus.Approved && r.DecidedAt >= start && r.DecidedAt < end, ct);
        return approved;
    }

    public static async Task<Contributions> ContributionsAsync(LimbasDb db, NumbersPeriod period, Head head, CancellationToken ct)
    {
        var now = await SumsAsync(db, period.From, period.To, ["modulo_aperto", "invio"], ct);
        var before = await SumsAsync(db, period.PreviousFrom, period.PreviousTo, ["modulo_aperto", "invio"], ct);

        var approved = await ApprovedAsync(db, period, ct);

        bool Opened(Sum r) => r.Metric == "modulo_aperto" && Funnel.Any(f => f.Forms.Contains(r.Dim1));
        var types = Funnel.Select(f => new FunnelRow(f.Type,
            now.Where(r => r.Metric == "modulo_aperto" && f.Forms.Contains(r.Dim1)).Sum(r => r.Count),
            now.Where(r => r.Metric == "invio" && r.Dim1 == f.Type && r.Dim2 == "ok").Sum(r => r.Count),
            approved.GetValueOrDefault(f.Type),
            now.Where(r => r.Metric == "invio" && r.Dim1 == f.Type && r.Dim2 != "ok").Sum(r => r.Count))).ToList();

        return new Contributions(head.Enabled, head.CountingSince, head.Period, Compare(now, before, Opened),
            Compare(now, before, r => r.Metric == "invio" && r.Dim2 == "ok"), approved.Values.Sum(), types,
            now.Where(r => r.Metric == "modulo_aperto" && r.Dim1 == "registrazione").Sum(r => r.Count));
    }

    public static async Task<Technical> TechnicalAsync(LimbasDb db, NumbersPeriod period, Head head, CancellationToken ct)
    {
        var now = await SumsAsync(db, period.From, period.To, ["429", "api"], ct);
        var all = now.Where(r => r.Metric == "api").GroupBy(r => r.Dim1).Select(g =>
        {
            long Of(Func<string, bool> f) => g.Where(r => f(r.Dim2)).Sum(r => r.Count);
            return new RouteRow(g.Key, g.Sum(r => r.Count), Of(d => d.StartsWith("4", StringComparison.Ordinal)),
                Of(d => d.StartsWith("5xx", StringComparison.Ordinal)), Of(d => d.EndsWith("/ge1s", StringComparison.Ordinal)));
        }).ToList();
        var main = MainRoutes.Select(m => all.FirstOrDefault(r => r.Route == m) ?? new RouteRow(m, 0, 0, 0, 0)).ToList();
        var routes = all.Where(r => r.Errors4xx + r.Errors5xx + r.Slow > 0)
            .OrderByDescending(r => r.Errors5xx).ThenByDescending(r => r.Slow).ThenByDescending(r => r.Errors4xx).ThenBy(r => r.Route, StringComparer.Ordinal)
            .Take(TopRoutes).ToList();
        return new Technical(head.Enabled, head.CountingSince, head.Period,
            By(now.Where(r => r.Metric == "429"), r => r.Dim1).Select(x => new Rejected(x.Key, x.Count)).ToList(), routes, main);
    }

    /// <summary>
    /// I totali per giorno (mai i testi cercati): le misure delle visite, e in più le persone al giorno, le cose nuove dell'archivio nei tre gruppi
    /// e le proposte in attesa a fine giornata. Ogni riga è `giorno,misura,dettaglio1,dettaglio2,conteggio`.
    /// </summary>
    public static async Task<string> CsvAsync(LimbasDb db, NumbersPeriod period, CancellationToken ct)
    {
        var rows = await db.MetricDaily.AsNoTracking().Where(m => m.Day >= period.From && m.Day <= period.To)
            .OrderBy(m => m.Day).ThenBy(m => m.Metric).ThenBy(m => m.Dim1).ThenBy(m => m.Dim2).ToListAsync(ct);
        var lines = rows.Select(r => (r.Day, r.Metric, r.Dim1, r.Dim2, Count: (long)r.Count)).ToList();
        lines.AddRange((await db.MetricDailyVisitors.AsNoTracking().Where(v => v.Day >= period.From && v.Day <= period.To && v.Scope == MetricsRecorder.SiteScope).ToListAsync(ct))
            .Select(v => (v.Day, "persone", "", "", (long)v.Visitors)));
        foreach (var d in (await ArchiveReport.BuildAsync(db, period, ct)).Daily)
        {
            var day = DateOnly.ParseExact(d.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            lines.Add((day, "archivio_nuovi", "forme_e_parole", "", d.Forms));
            lines.Add((day, "archivio_nuovi", "frasi_proverbi_corso", "", d.Phrases));
            lines.Add((day, "archivio_nuovi", "cultura_e_voci", "", d.Culture));
        }
        foreach (var q in await MetricsReport.QueueHistoryAsync(db, period, ct))
            lines.Add((DateOnly.ParseExact(q.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture), "coda_in_attesa", "", "", q.Pending));
        var csv = new StringBuilder("giorno,misura,dettaglio1,dettaglio2,conteggio\r\n");
        foreach (var r in lines.OrderBy(l => l.Day).ThenBy(l => l.Metric, StringComparer.Ordinal).ThenBy(l => l.Dim1, StringComparer.Ordinal).ThenBy(l => l.Dim2, StringComparer.Ordinal))
            csv.Append(PeriodDto.Day(r.Day)).Append(',').Append(Cell(r.Metric)).Append(',').Append(Cell(r.Dim1)).Append(',').Append(Cell(r.Dim2)).Append(',')
                .Append(r.Count.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        return csv.ToString();
    }

    /// <summary>Virgolette dove servono; un valore che un foglio di calcolo leggerebbe come formula si scrive come testo.</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) < 0 ? value : $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
