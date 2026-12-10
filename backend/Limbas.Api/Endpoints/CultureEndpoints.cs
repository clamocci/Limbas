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
    public record RiddleSet(string Id, string Title, Language Language, string? Place, IReadOnlyList<Riddle> Riddles, SourceInfo Source);
    public record CuriosityEntry(string Id, string Title, string? Preview, Language Language, string? Place);
    public record Overview(Featured? Featured, IReadOnlyList<RiddleSet> Riddles, IReadOnlyList<CuriosityEntry> Curiosities);
    public record Detail(string Id, string Kind, string Title, Language Language, string? Place, string? When, string? Intro, string? Note,
        IReadOnlyList<Pair> Verses, IReadOnlyList<Pair> Alternative, IReadOnlyList<Pair> Words, IReadOnlyList<Pair> Figures, IReadOnlyList<Riddle> Riddles, SourceInfo Source);

    public static void MapCulture(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/culture").RequireRateLimiting(PublicEndpoints.Policy);

        group.MapGet("", async (HttpContext ctx, LimbasDb db, TimeProvider clock, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            var day = CulturePeriod.Today(clock.GetUtcNow());
            var overview = await PublicEndpoints.Cached(cache, config, $"public:culture:{day:yyyy-MM-dd}", () => Build(db, day, ct));
            PublicEndpoints.Cache(ctx);
            return Results.Ok(overview);
        });

        group.MapGet("/{id}", async (string id, HttpContext ctx, LimbasDb db, CancellationToken ct) =>
        {
            var item = await (from i in db.CultureItems.AsNoTracking()
                              join l in db.Languages.AsNoTracking() on i.LanguageCode equals l.Code
                              where i.Id == id && i.Active
                              select new { Item = i, l.Name }).SingleOrDefaultAsync(ct);
            if (item is null) return Results.NotFound(new { error = "not_found" });
            var lines = await db.CultureLines.AsNoTracking().Where(l => l.ItemId == id).OrderBy(l => l.Position).ToListAsync(ct);
            IReadOnlyList<Pair> Of(string role) => lines.Where(l => l.Role == role).Select(l => new Pair(l.Text, l.Translation)).ToList();
            var found = item.Item;
            PublicEndpoints.Cache(ctx);
            return Results.Ok(new Detail(found.Id, found.Kind, found.Title, new Language(found.LanguageCode, item.Name), found.Place, found.When, found.Intro, found.Note,
                Of(CultureLineRoles.Verse), Of(CultureLineRoles.Alternative), Of(CultureLineRoles.Word), Of(CultureLineRoles.Figure),
                Riddles(lines), SourceOf(found)));
        });
    }

    private static SourceInfo SourceOf(CultureItem i) => new(i.SourceAuthor, i.SourceWork, i.SourcePublisher, i.SourceYear, i.SourcePage, i.SourceImageUrl, i.SourceCopyUrl, i.License);

    private static IReadOnlyList<Riddle> Riddles(IEnumerable<CultureLine> lines) =>
        lines.Where(l => l.Role == CultureLineRoles.Riddle).OrderBy(l => l.Position).Select(l => new Riddle(l.Text, l.Translation, l.Answer ?? "", l.AnswerTranslation ?? "")).ToList();

    private static async Task<Overview> Build(LimbasDb db, DateOnly day, CancellationToken ct)
    {
        var rows = await (from i in db.CultureItems.AsNoTracking()
                          join l in db.Languages.AsNoTracking() on i.LanguageCode equals l.Code
                          where i.Active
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
            .Select(r => new RiddleSet(r.Item.Id, r.Item.Title, LanguageOf(r.Item.LanguageCode), r.Item.Place, Riddles(riddleLines[r.Item.Id]), SourceOf(r.Item))).ToList();

        // Le curiosità senza testo non esistono: il caricamento non le prende, qui si controlla ancora.
        var curiosityItems = rows.Where(r => r.Item.Kind == CultureKinds.Curiosity).ToList();
        var curiosityIds = curiosityItems.Select(r => r.Item.Id).ToList();
        var withFigures = await db.CultureLines.AsNoTracking().Where(l => curiosityIds.Contains(l.ItemId) && l.Role == CultureLineRoles.Figure).Select(l => l.ItemId).Distinct().ToListAsync(ct);
        var curiosities = curiosityItems.Where(r => r.Item.Intro is not null || withFigures.Contains(r.Item.Id))
            .Select(r => new CuriosityEntry(r.Item.Id, r.Item.Title, r.Item.Preview, LanguageOf(r.Item.LanguageCode), r.Item.Place)).ToList();

        return new Overview(featured, sets, curiosities);
    }
}
