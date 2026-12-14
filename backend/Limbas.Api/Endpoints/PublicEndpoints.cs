// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Pagine pubbliche (home e ricerca dell'archivio): anonime, limitate per IP, in cache 60 secondi (nel browser e sul server).
/// Escono solo proposte approvate; un nome esce solo se la persona lo mostra (ShowName, soprannome, consenso, non sospesa) e la proposta non lo nasconde; mai email né id.
/// </summary>
public static class PublicEndpoints
{
    public const string Policy = "public-read";
    public const string ArchiveSlug = "archivio";
    public const string MacondoSlug = "macondo";
    public static readonly Guid ArchiveId = new("00000000-0000-0000-0000-00000000a002");
    public const int LatestCount = 8;
    public const int HeardCount = 3;
    public const int LeaderboardSize = 10;
    public const int SearchMax = 20;
    public const int LetterMax = 100;
    public const int QueryMin = 2;
    public const int QueryMax = 60;
    /// <summary>Secondi di cache in memoria della home e dell'indice di ricerca (`Public:CacheSeconds`, 0 = niente cache).</summary>
    public const int CacheSecondsDefault = 60;

    public record Voice(Guid Id, string Place);
    /// <summary>`Id` è quello della forma (serve per «Segnala»); le voci ci sono solo se la pubblicazione è accesa.
    /// `Credit` c'è solo per le forme importate: fonte, indirizzo della voce e licenza.</summary>
    public record Form(string Text, string Language, string LanguageName, string? Place, Guid Id, IReadOnlyList<Voice> Voices, Credit? Credit = null, string? Author = null);
    public record Entry(string Italian, string Category, IReadOnlyList<Form> Forms)
    {
        /// <summary>Una parola «locale»: in italiano non c'è una parola uguale. `Italian` è la sua forma; `Means` dice cosa vuol dire.</summary>
        public bool Local { get; init; }
        public string? Means { get; init; }
    }
    /// <summary>
    /// Un significato nella pagina di una parola: serve l'id della frase per proporre.
    /// `Example` è un uso italiano con la parola fra asterischi, solo per le parole con più categorie (null se non c'è).
    /// </summary>
    public record Meaning(Guid UnitId, string Italian, string Category, string? Example, IReadOnlyList<Form> Forms)
    {
        /// <summary>Per i verbi: una tabella per lingua e tempo, solo complete (la scelta del corso, altrimenti la prima approvata).</summary>
        public IReadOnlyList<VerbTable> Tenses { get; init; } = [];
        /// <summary>Una parola «locale» (progetto `locali`): `Italian` è la sua forma e `Means` cosa vuol dire, quello della forma approvata.</summary>
        public bool Local { get; init; }
        public string? Means { get; init; }
    }
    /// <summary>`Label` è la persona («io», «lui, lei»).</summary>
    public record TableForm(string Key, string Label, string Text);
    public record VerbTable(string Tense, string Language, string LanguageName, string Infinitive, IReadOnlyList<TableForm> Forms);
    public record Latest(string Italian, string Text, string Language, string LanguageName, string? Place, DateTimeOffset ApprovedAt, Credit? Credit = null);
    /// <summary>Una persona in classifica, con la lingua in cui ha più frasi approvate nel periodo.</summary>
    public record Leader(string Name, int Approved, string Language, string LanguageName);
    /// <summary>
    /// La voce di «Frasi e proverbi» in vetrina. `Kind`: proverb, idiom o daily. `Id` è quello della sua pagina:
    /// la forma per modi di dire e proverbi, la frase per quelle di tutti i giorni.
    /// </summary>
    public record Showcase(string Kind, Guid Id, string Text, string Italian, string Language, string LanguageName, string? Place, Credit? Credit);
    /// <summary>Una voce pubblicata per la sezione «Ascolta» della home: `Id` è quello della registrazione.</summary>
    public record Heard(Guid Id, string Italian, string Text, string Language, string LanguageName, string Place);
    public record HomeResponse(Entry? Featured, Showcase? Phrase, IReadOnlyList<Latest> Latest, object Leaderboard, IReadOnlyList<Heard> Heard);

    /// <summary>Un'unità attiva dell'archivio per la ricerca: italiano e forme approvate già normalizzati con <see cref="Fold"/>.</summary>
    private sealed record IndexEntry(Guid Id, string Key, string[] Forms, bool Local = false, string Means = "")
    {
        /// <summary>Le stesse forme con la loro lingua (per le statistiche delle ricerche).</summary>
        public (string Text, string Language)[] Spoken { get; init; } = [];
    }

    /// <summary>0 uguale esatto (italiano o forma); 1 inizia così e ha forme; 2 inizia così; 3 lo contiene e ha forme; 4 lo contiene.</summary>
    private static int SearchRank(IndexEntry e, string fq)
    {
        if (e.Key == fq || e.Forms.Any(f => f == fq)) return 0;
        if (e.Local && e.Means.Contains(fq, StringComparison.Ordinal) && !e.Key.Contains(fq, StringComparison.Ordinal)) return 5;   // solo dal significato: dopo chi lo ha nella parola
        var starts = e.Key.StartsWith(fq, StringComparison.Ordinal) || e.Forms.Any(f => f.StartsWith(fq, StringComparison.Ordinal));
        var translated = e.Forms.Length > 0;
        return starts ? (translated ? 1 : 2) : (translated ? 3 : 4);
    }

    public static void MapPublic(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1").RequireRateLimiting(Policy);

        group.MapGet("/home", async (HttpContext ctx, LimbasDb db, TimeProvider clock, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            var now = clock.GetUtcNow();
            // La vetrina cambia col giorno e la classifica col mese: la chiave è il giorno UTC.
            var home = await Cached(cache, config, HomeKey(now), () => BuildHome(db, now, VoiceEndpoints.Published(config), ct));
            Cache(ctx);
            return Results.Ok(home);
        });

        group.MapGet("/search", async (string? q, string? letter, HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            q = q?.Trim() ?? "";
            letter = letter?.Trim() ?? "";

            List<IndexEntry> found;
            if (q.Length > 0)
            {
                if (q.Length < QueryMin || q.Length > QueryMax) return Invalid();
                var fq = Fold(q);
                var index = await Cached(cache, config, IndexKey, () => BuildIndex(db, ct));
                // Corrisponde l'italiano o una forma approvata. Ordine: uguale esatto; poi chi inizia con q (prima le tradotte); poi chi lo contiene (prima le tradotte).
                // Con migliaia di parole senza forme, senza questo le tradotte sparirebbero sotto le altre.
                found = index.Where(e => e.Key.Contains(fq, StringComparison.Ordinal) || e.Forms.Any(f => f.Contains(fq, StringComparison.Ordinal))
                        || (e.Local && e.Means.Contains(fq, StringComparison.Ordinal)))
                    .OrderBy(e => SearchRank(e, fq))
                    .ThenBy(e => e.Key, StringComparer.Ordinal).ThenBy(e => e.Id)
                    .ToList();
            }
            else if (letter.Length == 1 && char.IsAsciiLetter(letter[0]))
            {
                var fl = letter.ToLowerInvariant();
                var index = await Cached(cache, config, IndexKey, () => BuildIndex(db, ct));
                found = index.Where(e => e.Forms.Length > 0 && e.Key.StartsWith(fl, StringComparison.Ordinal))
                    .OrderBy(e => e.Key, StringComparer.Ordinal).ThenBy(e => e.Id)
                    .ToList();
            }
            else return Invalid();

            var ids = found.Take(q.Length > 0 ? SearchMax : LetterMax).Select(e => e.Id).ToList();
            Cache(ctx);
            // La ricerca per testo trova anche i modi di dire e i proverbi, nel testo e nel significato.
            var sayings = q.Length > 0 ? await PhraseEndpoints.SearchSayings(db, cache, config, Fold(q), ct) : [];
            return Results.Ok(new { results = await Entries(db, ids, VoiceEndpoints.Published(config), ct), total = found.Count, sayings });
        });

        // La pagina di una parola: tutte le sue categorie, ciascuna con le forme approvate (anche nessuna).
        // `local` al posto di `it`: una parola che in italiano non ha una parola uguale (progetto `locali`). Due indirizzi, mai ambigui.
        group.MapGet("/word", async (string? it, string? local, HttpContext ctx, LimbasDb db, IConfiguration config, Metrics.MetricsRecorder metrics, CancellationToken ct) =>
        {
            if (!string.IsNullOrWhiteSpace(local)) return await LocalWord(local, ctx, db, config, metrics, ct);
            var word = TextRules.Normalize(it?.Trim() ?? "");
            if (word.Length == 0 || word.Length > QueryMax) return Invalid();
            var archiveId = await ProjectId(db, ArchiveSlug, ct);
            var ids = await db.Units.AsNoTracking().Where(u => u.ProjectId == archiveId && u.Active && u.Text == word)
                .OrderBy(u => u.Context).Select(u => u.Id).ToListAsync(ct);
            if (ids.Count == 0) return Results.NotFound(new { error = "unknown_word" });
            Cache(ctx);
            metrics.View(ctx, "scheda_parola", word, "it");
            var entries = await Entries(db, ids, VoiceEndpoints.Published(config), ct, withAuthors: true);
            var tables = await VerbTables(db, ids, ct);
            return Results.Ok(new
            {
                results = entries.Select((e, i) => new Meaning(ids[i], e.Italian, e.Category,
                    ids.Count > 1 ? Examples.Find(e.Italian, e.Category) : null, e.Forms) { Tenses = tables.GetValueOrDefault(ids[i]) ?? [] }),
            });
        });

        // Le lingue (chiave e nome) e i comuni della Sardegna: elenchi fissi, uguali per tutti.
        group.MapGet("/languages", async (HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            Cache(ctx);
            return Results.Ok(await db.Languages.AsNoTracking().OrderBy(l => l.Name)
                .Select(l => new { code = l.Code, name = l.Name, iso = l.Iso6393 }).ToListAsync(ct));
        });

        group.MapGet("/comuni", (HttpContext ctx) =>
        {
            Cache(ctx);
            return Results.Ok(Comuni.All.Select(c => new { name = c.Name, province = c.Province, language = c.Language, alsoSpoken = Comuni.AlsoSpoken(c.Name), lat = c.Lat, lon = c.Lon }));
        });
    }

    /// <summary>
    /// Che cosa trova una ricerca (`q` già senza accenti), con la regola di `/search`: `italiano` se la trova nelle parole italiane (o nel
    /// significato di un modo di dire), altrimenti la lingua delle forme che la contengono, `piu` se sono più d'una; vuoto se non trova niente.
    /// </summary>
    internal static async Task<(bool Found, string Matched)> Classify(LimbasDb db, IMemoryCache cache, IConfiguration config, string fq, CancellationToken ct)
    {
        var index = await Cached(cache, config, IndexKey, () => BuildIndex(db, ct));
        if (index.Any(e => e.Key.Contains(fq, StringComparison.Ordinal))) return (true, "italiano");
        var languages = index.SelectMany(e => e.Spoken).Where(f => f.Text.Contains(fq, StringComparison.Ordinal)).Select(f => f.Language).ToHashSet();
        if (languages.Count == 0 && index.Any(e => e.Local && e.Means.Contains(fq, StringComparison.Ordinal))) return (true, "italiano");
        var all = await PhraseEndpoints.All(db, cache, config, ct);
        var inMeaning = false;
        for (var i = 0; i < all.Sayings.Count; i++)
        {
            if (all.Folded[i].Text.Contains(fq, StringComparison.Ordinal)) languages.Add(all.Sayings[i].Language);
            else inMeaning |= all.Folded[i].Meaning.Contains(fq, StringComparison.Ordinal);
        }
        return languages.Count switch { 0 => (inMeaning, inMeaning ? "italiano" : ""), 1 => (true, languages.First()), _ => (true, "piu") };
    }

    /// <summary>Per un testo cercato: se oggi è una parola italiana dell'elenco, e in quali lingue ha una forma.</summary>
    internal static async Task<Func<string, (bool Listed, string[] Languages)>> TermLookup(LimbasDb db, IMemoryCache cache, IConfiguration config, CancellationToken ct)
    {
        var index = await Cached(cache, config, IndexKey, () => BuildIndex(db, ct));
        return term =>
        {
            var mine = index.Where(e => e.Key == term || e.Forms.Contains(term)).ToList();
            var spoken = mine.SelectMany(e => e.Spoken).Select(f => f.Language).ToHashSet();
            return (mine.Any(e => e.Key == term), Metrics.MetricsClassifier.Languages.Where(spoken.Contains).ToArray());
        };
    }

    /// <summary>La pagina di una parola locale: tutte le sue categorie, ciascuna con le forme approvate. Una parola spenta (nessuna forma approvata) non c'è.</summary>
    private static async Task<IResult> LocalWord(string local, HttpContext ctx, LimbasDb db, IConfiguration config, Metrics.MetricsRecorder metrics, CancellationToken ct)
    {
        var word = TextRules.Normalize(local.Trim()).ToLowerInvariant();
        if (word.Length == 0 || word.Length > QueryMax) return Invalid();
        var ids = await db.Units.AsNoTracking().Where(u => u.ProjectId == WordProjects.LocalId && u.Active && u.Text == word)
            .OrderBy(u => u.Context).Select(u => u.Id).ToListAsync(ct);
        if (ids.Count == 0) return Results.NotFound(new { error = "unknown_word" });
        Cache(ctx);
        metrics.View(ctx, "scheda_parola", word, "locale");
        var entries = await Entries(db, ids, VoiceEndpoints.Published(config), ct, withAuthors: true);
        return Results.Ok(new { results = entries.Select((e, i) => new Meaning(ids[i], e.Italian, e.Category, null, e.Forms) { Local = true, Means = e.Means }) });
    }

    /// <summary>
    /// Le tabelle dei verbi del corso per parola dell'archivio: per ogni tempo e lingua una sola, completa, che è la scelta del corso
    /// (se vale ancora) o la prima approvata. Le altre forme del verbo non c'entrano: restano nell'elenco delle forme.
    /// </summary>
    private static async Task<Dictionary<Guid, List<VerbTable>>> VerbTables(LimbasDb db, List<Guid> wordUnitIds, CancellationToken ct)
    {
        var cards = await db.CourseCards.AsNoTracking().Where(c => c.Kind == CourseProject.Verb && c.WordUnitId != null && wordUnitIds.Contains(c.WordUnitId.Value)).ToListAsync(ct);
        if (cards.Count == 0) return [];
        var cardIds = cards.Select(c => c.Id).ToList();
        var fields = (await db.CourseFields.AsNoTracking().Where(f => cardIds.Contains(f.CardId)).OrderBy(f => f.Position).ToListAsync(ct)).ToLookup(f => f.CardId);
        var unitIds = cards.Select(c => c.UnitId).ToList();
        var approved = await (from p in db.Proposals.AsNoTracking()
                              join l in db.Languages on p.LanguageCode equals l.Code
                              where unitIds.Contains(p.UnitId) && p.Status == ProposalStatus.Approved
                              orderby p.DecidedAt, p.Text
                              select new { p.Id, p.UnitId, p.LanguageCode, LanguageName = l.Name }).ToListAsync(ct);
        var ids = approved.Select(p => p.Id).ToList();
        var written = (await db.ProposalForms.AsNoTracking().Where(f => ids.Contains(f.ProposalId)).ToListAsync(ct)).ToLookup(f => f.ProposalId);
        var chosen = (await db.CourseChoices.AsNoTracking().Where(c => unitIds.Contains(c.UnitId)).ToListAsync(ct)).ToDictionary(c => (c.UnitId, c.LanguageCode), c => c.ProposalId);

        var result = new Dictionary<Guid, List<VerbTable>>();
        foreach (var card in cards.OrderBy(c => c.Position))
        {
            var keys = fields[card.Id].Select(f => f.Key).ToList();
            var complete = approved.Where(p => p.UnitId == card.UnitId && CourseRules.IsComplete(keys, written[p.Id].Select(f => f.Key))).ToList();
            foreach (var language in complete.GroupBy(p => p.LanguageCode).OrderBy(g => g.First().LanguageName, StringComparer.Ordinal))
            {
                var pick = chosen.TryGetValue((card.UnitId, language.Key), out var c) ? language.FirstOrDefault(p => p.Id == c) : null;
                pick ??= language.First();
                var forms = written[pick.Id].ToDictionary(f => f.Key, f => f.Text);
                result.TryAdd(card.WordUnitId!.Value, []);
                result[card.WordUnitId!.Value].Add(new VerbTable(card.Tense ?? CourseProject.Present, language.Key, pick.LanguageName,
                    forms.GetValueOrDefault(CourseProject.Infinitive, ""),
                    fields[card.Id].Select(f => new TableForm(f.Key, CourseProject.Person(f.Key) ?? f.Label, forms[f.Key])).ToList()));
            }
        }
        return result;
    }

    /// <summary>Minuscole e senza accenti (decomposizione NFD, segni diacritici tolti): la stessa regola per l'indice e per la domanda.</summary>
    /// <remarks>
    /// Sostituisce limbas.fold (migration RicercaSenzaAccenti), che si chiamava riga per riga a ogni richiesta.
    /// La migration è già applicata e resta com'è: la funzione rimane nel database ma il codice non la usa più.
    /// </remarks>
    public static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    // Catalogo e avanzamento sono in cache per ogni progetto e lingua: invece di tenere l'elenco delle chiavi, la «generazione» fa parte della
    // chiave e ogni invalidazione la cambia (le voci vecchie scadono da sole).
    private static int _catalogGeneration;
    internal static string CatalogKey(string kind, string slug, string? language = null) =>
        $"public:{kind}:{Volatile.Read(ref _catalogGeneration)}:{slug}:{language}";
    /// <summary>Secondi di cache in memoria di catalogo e avanzamento (`Public:CatalogCacheSeconds`, 0 = niente cache).</summary>
    internal static int CatalogCacheSeconds(IConfiguration config) => int.TryParse(config["Public:CatalogCacheSeconds"], out var s) ? s : 30;

    private const string IndexKey = "public:search-index";
    private static string HomeKey(DateTimeOffset now) => $"public:home:{now.UtcDateTime:yyyy-MM-dd}";

    /// <summary>Dopo una rimozione le pagine pubbliche si rifanno subito (nel browser resta al massimo un minuto).</summary>
    internal static void Forget(IMemoryCache cache, DateTimeOffset now)
    {
        Interlocked.Increment(ref _catalogGeneration);
        cache.Remove(IndexKey);
        cache.Remove(HomeKey(now));
        cache.Remove(PhraseEndpoints.CacheKey);
        cache.Remove(ArchiveEndpoints.CacheKey);
    }

    private static IResult Invalid() => Results.BadRequest(new { error = "invalid_query" });

    internal static void Cache(HttpContext ctx) => ctx.Response.Headers.CacheControl = "public, max-age=60";

    /// <summary>In cache in memoria per `Public:CacheSeconds` (scadenza assoluta); con 0 si legge sempre dal database.</summary>
    internal static async Task<T> Cached<T>(IMemoryCache cache, IConfiguration config, string key, Func<Task<T>> load)
    {
        var seconds = int.TryParse(config["Public:CacheSeconds"], out var s) ? s : CacheSecondsDefault;
        if (seconds <= 0) return await load();
        if (cache.TryGetValue(key, out T? hit) && hit is not null) return hit;
        var value = await load();
        cache.Set(key, value, TimeSpan.FromSeconds(seconds));
        return value;
    }

    private static Task<Guid> ProjectId(LimbasDb db, string slug, CancellationToken ct) =>
        db.Projects.AsNoTracking().Where(p => p.Slug == slug).Select(p => p.Id).SingleAsync(ct);

    private static async Task<HomeResponse> BuildHome(LimbasDb db, DateTimeOffset now, bool voices, CancellationToken ct)
    {
        var archiveId = await ProjectId(db, ArchiveSlug, ct);
        var archiveApproved = db.Proposals.AsNoTracking().Where(p => p.Status == ProposalStatus.Approved
            && db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == archiveId && u.Active));

        // In vetrina: una parola con forme approvate, la stessa per tutto il giorno (UTC).
        var day = now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var picked = await PickOfTheDay(db, archiveId, day, ct);
        var featured = picked.Count > 0 ? (await Entries(db, picked, voices, ct)).Single() : null;

        var latest = (await (from p in archiveApproved
                             join u in db.Units on p.UnitId equals u.Id
                             join l in db.Languages on p.LanguageCode equals l.Code
                             orderby p.DecidedAt descending, p.Id
                             select new { u.Text, Form = p.Text, l.Code, l.Name, p.Place, At = p.DecidedAt!.Value, p.License, p.Source, p.SourceUrl, p.CuratorId })
                            .Take(LatestCount).ToListAsync(ct))
            .Select(r => new Latest(r.Text, r.Form, r.Code, r.Name, r.Place, r.At, Credit.Of(r.License, r.Source, r.SourceUrl, r.CuratorId))).ToList();

        var monthStart = new DateTimeOffset(now.UtcDateTime.Year, now.UtcDateTime.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var leaderboard = new
        {
            month = await Leaderboard(db, monthStart, monthStart.AddMonths(1), ct),
            all = await Leaderboard(db, null, null, ct),
        };

        return new HomeResponse(featured, await PhraseOfTheDay(db, day, ct), latest, leaderboard, voices ? await LatestHeard(db, archiveId, ct) : []);
    }

    /// <summary>Le ultime voci pubblicate delle parole dell'archivio: stessa regola delle pagine (voce e forma approvate, parola attiva).</summary>
    private static async Task<List<Heard>> LatestHeard(LimbasDb db, Guid archiveId, CancellationToken ct) =>
        (await (from r in db.Recordings.AsNoTracking()
                join p in db.Proposals on r.ProposalId equals p.Id
                join u in db.Units on p.UnitId equals u.Id
                join l in db.Languages on p.LanguageCode equals l.Code
                where r.Status == RecordingStatus.Approved && r.FileName != null && p.Status == ProposalStatus.Approved && u.ProjectId == archiveId && u.Active
                orderby r.DecidedAt descending, r.Id
                select new { r.Id, Italian = u.Text, p.Text, l.Code, l.Name, r.Place }).Take(HeardCount).ToListAsync(ct))
        .Select(r => new Heard(r.Id, r.Italian, r.Text, r.Code, r.Name, r.Place)).ToList();

    /// <summary>
    /// L'unità attiva del progetto con almeno una forma approvata scelta per oggi (nessuna: elenco vuoto).
    /// L'ordine per md5(giorno || id) la sceglie nel database, senza scaricare gli id; cambia col giorno.
    /// </summary>
    private static Task<List<Guid>> PickOfTheDay(LimbasDb db, Guid projectId, string day, CancellationToken ct) =>
        db.Database.SqlQuery<Guid>($"""
            SELECT u."Id" AS "Value" FROM limbas.units u
            WHERE u."ProjectId" = {projectId} AND u."Active"
              AND EXISTS (SELECT 1 FROM limbas.proposals p WHERE p."UnitId" = u."Id" AND p."Status" = 'Approved')
            ORDER BY md5({day} || u."Id"::text)
            LIMIT 1
            """).ToListAsync(ct);

    /// <summary>Un proverbio o un modo di dire; se non ce ne sono, una frase di tutti i giorni tradotta.</summary>
    private static async Task<Showcase?> PhraseOfTheDay(LimbasDb db, string day, CancellationToken ct)
    {
        var project = PhraseProjects.SayingsId;
        var picked = await PickOfTheDay(db, project, day, ct);
        if (picked.Count == 0) picked = await PickOfTheDay(db, project = PhraseProjects.DailyId, day, ct);
        if (picked.Count == 0) return null;

        var unit = picked[0];
        var row = await (from p in db.Proposals.AsNoTracking()
                         join u in db.Units on p.UnitId equals u.Id
                         join l in db.Languages on p.LanguageCode equals l.Code
                         where p.UnitId == unit && p.Status == ProposalStatus.Approved
                         orderby p.DecidedAt, p.Id
                         select new { p.Id, p.Text, Italian = u.Text, l.Code, l.Name, p.Place, p.License, p.Source, p.SourceUrl, p.CuratorId }).FirstAsync(ct);
        var saying = project == PhraseProjects.SayingsId
            ? await db.Sayings.AsNoTracking().SingleAsync(d => d.ProposalId == row.Id, ct)
            : null;
        return new Showcase(saying?.Kind ?? "daily", saying is null ? unit : row.Id, row.Text, saying?.Meaning ?? row.Italian,
            row.Code, row.Name, row.Place, Credit.Of(row.License, row.Source, row.SourceUrl, row.CuratorId));
    }

    /// <summary>Le unità attive dell'archivio con l'italiano e le forme approvate normalizzati: si filtra in memoria, mai riga per riga nel database.</summary>
    private static async Task<List<IndexEntry>> BuildIndex(LimbasDb db, CancellationToken ct)
    {
        var archiveId = await ProjectId(db, ArchiveSlug, ct);
        var localId = WordProjects.LocalId;
        // Una parola aggiunta da una persona sta qui solo se è accesa, cioè solo se ha una forma approvata.
        var units = await db.Units.AsNoTracking().Where(u => (u.ProjectId == archiveId || u.ProjectId == localId) && u.Active)
            .Select(u => new { u.Id, u.ProjectId, u.Text }).ToListAsync(ct);
        var forms = (await (from p in db.Proposals.AsNoTracking()
                            join u in db.Units on p.UnitId equals u.Id
                            where (u.ProjectId == archiveId || u.ProjectId == localId) && u.Active && p.Status == ProposalStatus.Approved
                            select new { p.UnitId, p.Text, p.LanguageCode }).ToListAsync(ct))
            .ToLookup(f => f.UnitId, f => (Text: Fold(f.Text), Language: f.LanguageCode));
        var means = (await (from p in db.Proposals.AsNoTracking()
                            join d in db.WordDetails on p.Id equals d.ProposalId
                            join u in db.Units on p.UnitId equals u.Id
                            where u.ProjectId == localId && u.Active && p.Status == ProposalStatus.Approved
                            select new { p.UnitId, d.Meaning }).ToListAsync(ct))
            .GroupBy(x => x.UnitId).ToDictionary(g => g.Key, g => Fold(string.Join(' ', g.Select(x => x.Meaning))));
        return units.Select(u => new IndexEntry(u.Id, Fold(u.Text), forms[u.Id].Select(f => f.Text).Distinct().ToArray(), u.ProjectId == localId, means.GetValueOrDefault(u.Id, ""))
            { Spoken = forms[u.Id].ToArray() }).ToList();
    }

    /// <summary>Le unità nell'ordine dato, ciascuna con tutte le sue forme approvate (anche nessuna).</summary>
    private static async Task<List<Entry>> Entries(LimbasDb db, List<Guid> ids, bool publishVoices, CancellationToken ct, bool withAuthors = false)
    {
        var units = await db.Units.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Text, u.Context, Local = u.ProjectId == WordProjects.LocalId }).ToDictionaryAsync(u => u.Id, ct);
        // Cosa vuol dire una parola locale: quello della prima forma approvata che lo dice.
        var meant = (await (from p in db.Proposals.AsNoTracking()
                            join d in db.WordDetails on p.Id equals d.ProposalId
                            where ids.Contains(p.UnitId) && p.Status == ProposalStatus.Approved
                            orderby p.DecidedAt, p.Id
                            select new { p.UnitId, d.Meaning }).ToListAsync(ct))
            .GroupBy(x => x.UnitId).ToDictionary(g => g.Key, g => g.First().Meaning);
        var forms = await (from p in db.Proposals.AsNoTracking()
                           join l in db.Languages on p.LanguageCode equals l.Code
                           where ids.Contains(p.UnitId) && p.Status == ProposalStatus.Approved
                           orderby p.LanguageCode, p.DecidedAt, p.Text
                           select new { p.UnitId, p.Id, p.Text, l.Code, l.Name, p.Place, p.License, p.Source, p.SourceUrl, p.CuratorId }).ToListAsync(ct);
        var voices = !publishVoices ? [] : await (from r in db.Recordings.AsNoTracking()
                                                  join p in db.Proposals on r.ProposalId equals p.Id
                                                  where ids.Contains(p.UnitId) && p.Status == ProposalStatus.Approved && r.Status == RecordingStatus.Approved
                                                  orderby r.DecidedAt, r.Place
                                                  select new { r.ProposalId, r.Id, r.Place }).ToListAsync(ct);
        var byForm = voices.ToLookup(v => v.ProposalId, v => new Voice(v.Id, v.Place));
        // I nomi escono solo dalla pagina della parola, l'unica che li mostra.
        var authors = withAuthors ? await Authors(db, forms.Select(f => f.Id).ToList(), ct) : [];
        var byUnit = forms.ToLookup(f => f.UnitId, f => new Form(f.Text, f.Code, f.Name, f.Place, f.Id, byForm[f.Id].ToList(),
            Credit.Of(f.License, f.Source, f.SourceUrl, f.CuratorId), authors.GetValueOrDefault(f.Id)));
        return ids.Select(id => new Entry(units[id].Text, units[id].Context, byUnit[id].ToList()) { Local = units[id].Local, Means = units[id].Local ? meant.GetValueOrDefault(id) : null }).ToList();
    }

    /// <summary>
    /// Il soprannome di chi ha scritto ciascuna forma, solo se si può mostrare: stessa regola della classifica
    /// (una correzione vale per l'autore dell'originale; nome nascosto, persona non mostrabile o sospesa: niente).
    /// </summary>
    private static async Task<Dictionary<Guid, string>> Authors(LimbasDb db, List<Guid> proposalIds, CancellationToken ct) =>
        await (from p in db.Proposals.AsNoTracking()
               where proposalIds.Contains(p.Id)
               join o0 in db.Proposals on p.OriginalProposalId equals (Guid?)o0.Id into og
               from o in og.DefaultIfEmpty()
               select new
               {
                   p.Id,
                   AuthorId = o != null ? o.AuthorId : p.AuthorId,
                   Hidden = o != null ? o.AuthorNameHidden : p.AuthorNameHidden,
               } into c
               where !c.Hidden
               join u in db.Users on c.AuthorId equals (Guid?)u.Id
               where u.ShowName && u.Nickname != null && u.ConsentAt != null && !u.IsSuspended
               select new { c.Id, u.Nickname }).ToDictionaryAsync(r => r.Id, r => r.Nickname!, ct);

    /// <summary>
    /// Chi ha scritto più proposte approvate (su entrambi i progetti), dentro [start, end) se dato.
    /// Una correzione del curatore (OriginalProposalId) conta per l'autore dell'originale, con il nome nascosto o no dell'originale,
    /// come nei ringraziamenti del catalogo (CatalogBuilder.ContributorsAsync).
    /// Contano solo le proposte con il nome visibile, di persone mostrabili; le altre si escludono, non si anonimizzano.
    /// La lingua è quella con più frasi della persona nel periodo (a parità, il codice minore).
    /// </summary>
    private static async Task<List<Leader>> Leaderboard(LimbasDb db, DateTimeOffset? start, DateTimeOffset? end, CancellationToken ct)
    {
        var rows = await (from p in db.Proposals.AsNoTracking()
                          where p.Status == ProposalStatus.Approved
                                && db.Units.Any(x => x.Id == p.UnitId && db.Projects.Any(pr => pr.Id == x.ProjectId && (pr.Slug == ArchiveSlug || pr.Slug == MacondoSlug || pr.Slug == WordProjects.Local)))
                                && (start == null || p.DecidedAt >= start) && (end == null || p.DecidedAt < end)
                          join o0 in db.Proposals on p.OriginalProposalId equals (Guid?)o0.Id into og
                          from o in og.DefaultIfEmpty()
                          select new
                          {
                              p.LanguageCode,
                              AuthorId = o != null ? o.AuthorId : p.AuthorId,
                              Hidden = o != null ? o.AuthorNameHidden : p.AuthorNameHidden,
                          } into c
                          where !c.Hidden
                          join u in db.Users on c.AuthorId equals (Guid?)u.Id
                          where u.ShowName && u.Nickname != null && u.ConsentAt != null && !u.IsSuspended
                          group c by new { u.Id, u.Nickname, c.LanguageCode } into g
                          select new { g.Key.Id, g.Key.Nickname, g.Key.LanguageCode, Count = g.Count() }).ToListAsync(ct);
        var names = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
        return rows.GroupBy(r => r.Id)
            .Select(g =>
            {
                var main = g.OrderByDescending(r => r.Count).ThenBy(r => r.LanguageCode, StringComparer.Ordinal).First();
                return new { main.Nickname, Count = g.Sum(r => r.Count), main.LanguageCode };
            })
            .OrderByDescending(r => r.Count)
            .ThenBy(r => r.Nickname, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Nickname, StringComparer.Ordinal)
            .Take(LeaderboardSize)
            .Select(r => new Leader(r.Nickname!, r.Count, r.LanguageCode, names.GetValueOrDefault(r.LanguageCode, r.LanguageCode)))
            .ToList();
    }
}
