// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// «Cultura»: canti, filastrocche, ninne nanne, indovinelli e curiosità (sola lettura in C1: i contenuti vengono da `data/cultura`, `make cultura`).
/// Rotte pubbliche, con la stessa cache e gli stessi limiti delle altre. Esce solo ciò che è acceso (verificato, con fonte, ancora nel file).
/// «In evidenza» lo decide solo il server dal calendario (<see cref="CulturePeriod"/>, giorno di Roma): le pagine non ricalcolano niente.
/// Il testo e la traduzione viaggiano come righe in coppia, mai come HTML.
/// </summary>
public static class CultureEndpoints
{
    public const int PreviewVerses = 3;

    public record Language(string Code, string Name);
    public record SourceInfo(string Author, string Work, string? Publisher, int Year, string Page, string PageImage, string? Copy, string License);
    public record Pair(string Text, string Translation);
    public record Riddle(string Question, string Italian, string Answer, string AnswerItalian);
    public record Featured(string Id, string Kind, string Title, Language Language, string? Place, string? When, string? Preview, IReadOnlyList<string> Verses, bool MoreVerses, bool InPeriod);
    public record RiddleSet(string Id, string Title, Language Language, string? Place, IReadOnlyList<Riddle> Riddles, SourceInfo Source, string? Note = null);
    public record CuriosityEntry(string Id, string Title, string? Preview, Language Language, string? Place);
    /// <summary>I conteggi delle quattro sezioni: lo stesso numero che dà `total` di `/items?section=…`.</summary>
    public record SectionCounts(int Filastrocche, int Indovinelli, int Poesie, int Curiosita);
    /// <summary>Al massimo due elementi per sezione, i più recenti.</summary>
    public record SectionTeasers(IReadOnlyList<CultureQueries.ItemSummary> Filastrocche, IReadOnlyList<CultureQueries.ItemSummary> Indovinelli,
        IReadOnlyList<CultureQueries.ItemSummary> Poesie, IReadOnlyList<CultureQueries.ItemSummary> Curiosita);
    public record Overview(Featured? Featured, IReadOnlyList<RiddleSet> Riddles, IReadOnlyList<CuriosityEntry> Curiosities, SectionCounts Sections, SectionTeasers Teasers);
    public record Quote(string Text, string Page, string ImageUrl);
    /// <summary>`UnitId` c'è solo se la parola ha una forma approvata e pubblica nell'archivio in quella lingua.</summary>
    public record FigureWord(string Word, string Language, Guid? UnitId);
    /// <summary>La scheda di una figura. `Looks`, `Threatens`, `WhenWhere` nulli = la fonte non lo dice (lo scrive il sito, mai il server).</summary>
    public record Figure(string Name, string Summary, string? Looks, string? Threatens, string? WhenWhere, Quote? Quote, IReadOnlyList<FigureWord> Words);
    /// <summary>Da dove viene un contributo; null per gli elementi dei file.</summary>
    public record Origin(string Kind, string? Note);
    /// <summary>I diritti di un contributo, con la frase già pronta; `Free` e `ProtectedUntil` solo per una poesia. Null per gli elementi dei file.</summary>
    public record Rights(string Licence, bool? Free, int? ProtectedUntil, string Text);
    public record Detail(string Id, string Kind, string Title, Language Language, string? Place, string? When, string? Intro, string? Note,
        IReadOnlyList<Pair> Verses, IReadOnlyList<Pair> Alternative, IReadOnlyList<Pair> Words, IReadOnlyList<Figure> Figures, IReadOnlyList<Riddle> Riddles, SourceInfo Source,
        IReadOnlyList<CultureQueries.TopicRef> Topics, CultureQueries.AuthorFull? Author,
        CultureQueries.InsertedBy? InsertedBy = null, Origin? Origin = null, Rights? Rights = null, ReadingRef? Reading = null);
    /// <summary>La registrazione approvata di chi legge la poesia: c'è solo se la pubblicazione delle voci è accesa (`Voices:Publish`).</summary>
    public record ReadingRef(Guid Id, double Seconds);

    public static void MapCulture(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/culture").RequireRateLimiting(PublicEndpoints.Policy);

        group.MapGet("", async (HttpContext ctx, LimbasDb db, TimeProvider clock, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            var day = CulturePeriod.Today(clock.GetUtcNow());
            var overview = await PublicEndpoints.Cached(cache, config, OverviewKey(day), () => Build(db, day, ct));
            PublicEndpoints.Cache(ctx);
            return Results.Ok(overview);
        });

        group.MapCultureSections();

        group.MapGet("/{id}", async (string id, HttpContext ctx, LimbasDb db, TimeProvider clock, IConfiguration config, Metrics.MetricsRecorder metrics, CancellationToken ct) =>
        {
            var item = await (from i in db.CultureItems.AsNoTracking()
                              join l in db.Languages.AsNoTracking() on i.LanguageCode equals l.Code
                              where i.Id == id && i.Active && i.Status == CultureStatus.Approved
                              select new { Item = i, l.Name }).SingleOrDefaultAsync(ct);
            if (item is null) return Results.NotFound(new { error = "not_found" });
            PublicEndpoints.Cache(ctx);
            metrics.View(ctx, "pezzo_cultura", item.Item.Id, item.Item.Kind);
            var detail = await BuildDetail(db, item.Item, item.Name, CulturePeriod.Today(clock.GetUtcNow()).Year, ct);
            if (VoiceEndpoints.Published(config) && await db.CultureReadings.AsNoTracking().Where(r => r.ItemId == id && r.Status == RecordingStatus.Approved)
                    .Select(r => new { r.Id, r.DurationMs }).FirstOrDefaultAsync(ct) is { } reading)
                detail = detail with { Reading = new ReadingRef(reading.Id, reading.DurationMs / 1000.0) };
            return Results.Ok(detail);
        });
    }

    /// <summary>La forma pubblica di un elemento. Chi chiama decide se l'elemento si può vedere: qui si legge soltanto.</summary>
    public static async Task<Detail> BuildDetail(LimbasDb db, CultureItem found, string languageName, int year, CancellationToken ct)
    {
        var id = found.Id;
        var lines = await db.CultureLines.AsNoTracking().Where(l => l.ItemId == id).OrderBy(l => l.Position).ToListAsync(ct);
        IReadOnlyList<Pair> Of(string role) => lines.Where(l => l.Role == role).Select(l => new Pair(l.Text, l.Translation)).ToList();
        var topics = (await db.CultureItemTopics.AsNoTracking().Where(t => t.ItemId == id).ToListAsync(ct))
            .OrderBy(t => CultureTopics.Order(t.Topic)).Select(t => new CultureQueries.TopicRef(t.Topic, CultureTopics.Label(t.Topic))).ToList();
        var author = found.AuthorId is { } authorId ? await db.CultureAuthors.AsNoTracking().SingleOrDefaultAsync(a => a.Id == authorId, ct) : null;
        var insertedBy = CultureQueries.InsertedByOf(found, await CultureQueries.Submitters(db, [found], ct));
        return new Detail(found.Id, found.Kind, found.Title, new Language(found.LanguageCode, languageName), found.Place, found.When, found.Intro, found.Note,
            Of(CultureLineRoles.Verse), Of(CultureLineRoles.Alternative), Of(CultureLineRoles.Word), await FiguresOf(db, id, ct),
            Riddles(lines), SourceOf(found), topics, author is null ? null : CultureQueries.Full(author),
            insertedBy, OriginOf(found), RightsOf(found, author, year));
    }

    public static Origin? OriginOf(CultureItem i) => i.OriginKind is null ? null : new Origin(i.OriginKind, i.OriginNote);

    /// <summary>I diritti di un contributo, all'anno dato; i file non li dichiarano qui (hanno la loro fonte e licenza).</summary>
    public static Rights? RightsOf(CultureItem i, CultureAuthor? author, int year)
    {
        if (!CultureContributions.IsContribution(i.SourceFile)) return null;
        if (author is null) return new Rights(i.License, null, null, CultureRights.DescribeTradition(i.OriginKind == CultureOrigins.Printed ? i.OriginNote : null));
        return new Rights(i.License, CultureRights.IsFree(author.DiedYear, year), CultureRights.ProtectedUntil(author.DiedYear), CultureRights.Describe(author.Name, author.DiedYear, year));
    }

    /// <summary>Dopo una decisione la panoramica del giorno si rifà subito (le altre rotte non sono in cache).</summary>
    public static void Forget(IMemoryCache cache, TimeProvider clock) => cache.Remove(OverviewKey(CulturePeriod.Today(clock.GetUtcNow())));

    private static string OverviewKey(DateOnly day) => $"public:culture:{day:yyyy-MM-dd}";

    private static SourceInfo SourceOf(CultureItem i) => new(i.SourceAuthor, i.SourceWork, i.SourcePublisher, i.SourceYear, i.SourcePage, i.SourceImageUrl, i.SourceCopyUrl, i.License);

    private static IReadOnlyList<Riddle> Riddles(IEnumerable<CultureLine> lines) =>
        lines.Where(l => l.Role == CultureLineRoles.Riddle).OrderBy(l => l.Position).Select(l => new Riddle(l.Text, l.Translation, l.Answer ?? "", l.AnswerTranslation ?? "")).ToList();

    /// <summary>Le schede di una curiosità con le parole collegate; le parole si risolvono con l'archivio in una sola interrogazione.</summary>
    private static async Task<IReadOnlyList<Figure>> FiguresOf(LimbasDb db, string id, CancellationToken ct)
    {
        var figures = await db.CultureFigures.AsNoTracking().Where(f => f.ItemId == id).OrderBy(f => f.Position).ToListAsync(ct);
        if (figures.Count == 0) return [];
        var words = await db.CultureFigureWords.AsNoTracking().Where(w => w.ItemId == id).OrderBy(w => w.FigurePosition).ThenBy(w => w.Position).ToListAsync(ct);
        var units = await CultureWordLinks.Resolve(db, words.Select(w => (w.LanguageCode, w.Word)), ct);
        return figures.Select(f => new Figure(f.Name, f.Summary, f.Looks, f.Threatens, f.WhenWhere,
            f.QuoteText is null ? null : new Quote(f.QuoteText, f.QuotePage!, f.QuoteImageUrl!),
            words.Where(w => w.FigurePosition == f.Position).Select(w => new FigureWord(w.Word, w.LanguageCode, units.TryGetValue((w.LanguageCode, CultureKeys.Fold(w.Word)), out var unit) ? unit : null)).ToList())).ToList();
    }

    private static async Task<Overview> Build(LimbasDb db, DateOnly day, CancellationToken ct)
    {
        var rows = await (from i in db.CultureItems.AsNoTracking()
                          join l in db.Languages.AsNoTracking() on i.LanguageCode equals l.Code
                          where i.Active && i.Status == CultureStatus.Approved
                          orderby i.LoadedAt, i.Id
                          select new { Item = i, LanguageName = l.Name }).ToListAsync(ct);
        Language LanguageOf(string code) => new(code, rows.First(r => r.Item.LanguageCode == code).LanguageName);

        var (picked, inPeriod) = CulturePeriod.Featured(rows.Where(r => CultureKinds.Featurable.Contains(r.Item.Kind)),
            r => r.Item.PeriodFrom, r => r.Item.PeriodTo, r => r.Item.LoadedAt, day);
        Featured? featured = null;
        if (picked is not null)
        {
            var verses = await db.CultureLines.AsNoTracking().Where(l => l.ItemId == picked.Item.Id && l.Role == CultureLineRoles.Verse)
                .OrderBy(l => l.Position).Take(PreviewVerses + 1).Select(l => l.Text).ToListAsync(ct);
            var i = picked.Item;
            featured = new Featured(i.Id, i.Kind, i.Title, LanguageOf(i.LanguageCode), i.Place, i.When, i.Preview, verses.Take(PreviewVerses).ToList(), verses.Count > PreviewVerses, inPeriod);
        }

        var riddleItems = rows.Where(r => r.Item.Kind == CultureKinds.Riddles).ToList();
        var riddleIds = riddleItems.Select(r => r.Item.Id).ToList();
        var riddleLines = (await db.CultureLines.AsNoTracking().Where(l => riddleIds.Contains(l.ItemId) && l.Role == CultureLineRoles.Riddle).ToListAsync(ct))
            .GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.AsEnumerable());
        var sets = riddleItems.Where(r => riddleLines.ContainsKey(r.Item.Id))
            .Select(r => new RiddleSet(r.Item.Id, r.Item.Title, LanguageOf(r.Item.LanguageCode), r.Item.Place, Riddles(riddleLines[r.Item.Id]), SourceOf(r.Item),
                CultureContributions.IsContribution(r.Item.SourceFile) ? r.Item.Note : null)).ToList();

        // Le curiosità senza testo non esistono: il caricamento non le prende, qui si controlla ancora.
        var curiosityItems = rows.Where(r => r.Item.Kind == CultureKinds.Curiosity).ToList();
        var curiosityIds = curiosityItems.Select(r => r.Item.Id).ToList();
        var withFigures = await db.CultureFigures.AsNoTracking().Where(f => curiosityIds.Contains(f.ItemId)).Select(f => f.ItemId).Distinct().ToListAsync(ct);
        var curiosities = curiosityItems.Where(r => r.Item.Intro is not null || withFigures.Contains(r.Item.Id))
            .Select(r => new CuriosityEntry(r.Item.Id, r.Item.Title, r.Item.Preview, LanguageOf(r.Item.LanguageCode), r.Item.Place)).ToList();

        return new Overview(featured, sets, curiosities, await Counts(db, ct), await Teasers(db, ct));
    }

    private static async Task<SectionCounts> Counts(LimbasDb db, CancellationToken ct)
    {
        var byKind = await CultureQueries.Visible(db).GroupBy(i => i.Kind).Select(g => new { Kind = g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Kind, x => x.N, ct);
        int Of(string section) => CultureSections.KindsOf(section)!.Sum(k => byKind.GetValueOrDefault(k));
        return new SectionCounts(Of(CultureSections.Rhymes), Of(CultureSections.Riddles), Of(CultureSections.Poems), Of(CultureSections.Curiosities));
    }

    private static async Task<SectionTeasers> Teasers(LimbasDb db, CancellationToken ct)
    {
        async Task<IReadOnlyList<CultureQueries.ItemSummary>> Of(string section)
        {
            var kinds = CultureSections.KindsOf(section)!;
            var rows = await CultureQueries.Newest(CultureQueries.Visible(db).Where(i => kinds.Contains(i.Kind))).Take(CultureQueries.TeaserCount).ToListAsync(ct);
            return await CultureQueries.Summaries(db, rows, ct);
        }
        return new SectionTeasers(await Of(CultureSections.Rhymes), await Of(CultureSections.Riddles), await Of(CultureSections.Poems), await Of(CultureSections.Curiosities));
    }
}
