// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Le forme pubbliche delle sezioni di «Cultura» e le interrogazioni che le riempiono (elenchi, faccette, autori).
/// Esce solo ciò che è acceso (verificato, con fonte, ancora nel file): una sola definizione di «visibile» per tutte le rotte.
/// Le ricerche non costruiscono mai espressioni dell'utente: `q` si confronta come sottostringa del testo già normalizzato (<see cref="CultureKeys"/>).
/// </summary>
public static class CultureQueries
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;
    public const int QueryMax = 60;
    public const int TeaserCount = 2;

    public record TopicRef(string Key, string Label);
    public record AuthorRef(Guid Id, string Name, string Place, int Born, int? Died);
    /// <summary>Chi ha inserito: il soprannome (o «una persona») e come si presenta; null per i file e per chi ha cancellato l'account.</summary>
    public record InsertedBy(string Name, string? Relation);
    public record SourceLabel(string Label);
    public record ItemSummary(string Id, string Kind, string Title, CultureEndpoints.Language Language, string? Place, IReadOnlyList<TopicRef> Topics,
        CultureEndpoints.Pair? FirstVerse, AuthorRef? Author, InsertedBy? InsertedBy, SourceLabel Source);
    public record LanguageCount(string Code, string Name, int Count);
    public record PlaceCount(string Name, int Count);
    public record TopicCount(string Key, string Label, int Count);
    public record ItemFacets(IReadOnlyList<LanguageCount> Languages, IReadOnlyList<PlaceCount> Places, IReadOnlyList<TopicCount> Topics);
    public record ItemsPage(int Total, IReadOnlyList<ItemSummary> Items, ItemFacets Facets);
    public record AuthorSummary(Guid Id, string Name, string Place, int Born, bool BornApprox, int? Died, IReadOnlyList<CultureEndpoints.Language> Languages, int PoemCount);
    public record AuthorFacets(IReadOnlyList<LanguageCount> Languages, IReadOnlyList<PlaceCount> Places);
    public record AuthorsPage(int Total, IReadOnlyList<AuthorSummary> Authors, AuthorFacets Facets);
    public record AuthorFull(Guid Id, string Name, string Place, int Born, bool BornApprox, int? Died, string? Bio, string? BioBy);
    public record Homonym(Guid Id, string Name, string Place, int Born, int? Died);
    public record AuthorDetail(Guid Id, string Name, string Place, int Born, bool BornApprox, int? Died, string? Bio, string? BioBy,
        IReadOnlyList<CultureEndpoints.Language> Languages, IReadOnlyList<ItemSummary> Poems, IReadOnlyList<Homonym> Homonyms);

    /// <summary>I filtri di `/items`. `Kind`, `Section` e `Author` valgono sempre; gli altri tre, ognuno con la sua faccetta, si escludono a turno.</summary>
    public sealed record ItemFilter(string[] Kinds, string? Kind, string? Language, string? Place, string? Topic, string? Folded, Guid? Author);

    /// <summary>Gli elementi che il pubblico può vedere. Una curiosità senza testo non esiste (il caricamento non la prende: qui si controlla ancora).</summary>
    public static IQueryable<CultureItem> Visible(LimbasDb db) =>
        db.CultureItems.AsNoTracking().Where(i => i.Active && i.Status == CultureStatus.Approved && (i.Kind != CultureKinds.Curiosity || i.Intro != null || db.CultureFigures.Any(f => f.ItemId == i.Id)));

    public static IQueryable<CultureItem> Apply(LimbasDb db, IQueryable<CultureItem> q, ItemFilter f, string? without = null)
    {
        q = q.Where(i => f.Kinds.Contains(i.Kind));
        if (f.Kind is not null) q = q.Where(i => i.Kind == f.Kind);
        if (f.Author is { } author) q = q.Where(i => i.AuthorId == author);
        if (f.Language is not null && without != "language") q = q.Where(i => i.LanguageCode == f.Language);
        if (f.Place is not null && without != "place") q = q.Where(i => i.Place == f.Place);
        if (f.Topic is not null && without != "topic") q = q.Where(i => db.CultureItemTopics.Any(t => t.ItemId == i.Id && t.Topic == f.Topic));
        if (f.Folded is { Length: > 0 } text)
            q = q.Where(i => i.SearchText.Contains(text) || db.CultureAuthors.Any(a => a.Id == i.AuthorId && a.NameKey.Contains(text)));
        return q;
    }

    public static IOrderedQueryable<CultureItem> Newest(IQueryable<CultureItem> q) => q.OrderByDescending(i => i.LoadedAt).ThenBy(i => i.Id);

    /// <summary>«p. 90» per una pagina di libro (un numero o un intervallo); altrimenti il nome della pagina fra virgolette, come «Nanneddu meu» (una pagina di Wikisource non ha un numero).</summary>
    public static string PageLabel(string page) => page.Length > 0 && char.IsDigit(page[0]) ? $"p. {page}" : $"«{page}»";

    public static string Label(CultureItem i) => CultureContributions.IsContribution(i.SourceFile) ? $"Contributo, {i.SourceYear}" : $"{i.SourceAuthor}, {i.SourceYear}, {PageLabel(i.SourcePage)}";

    /// <summary>Chi ha inserito un contributo: mai email né id. Senza una persona (file, account cancellato) non c'è nessuno da nominare.</summary>
    public static InsertedBy? InsertedByOf(CultureItem i, IReadOnlyDictionary<Guid, User> users) =>
        i.SubmittedBy is { } id && users.TryGetValue(id, out var u) && u.Nickname is not null
            ? new InsertedBy(AvatarEndpoints.PublicName(u) ? u.Nickname! : "una persona", CultureRights.RelationText(i.AuthorRelation, i.RelationWord))
            : null;

    /// <summary>Le persone che hanno inserito gli elementi dati: una sola interrogazione.</summary>
    public static async Task<Dictionary<Guid, User>> Submitters(LimbasDb db, IEnumerable<CultureItem> items, CancellationToken ct)
    {
        var ids = items.Where(i => i.SubmittedBy != null).Select(i => i.SubmittedBy!.Value).Distinct().ToList();
        return ids.Count == 0 ? [] : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
    }

    /// <summary>Le righe di una pagina di elementi in forma pubblica, con le query raccolte (lingue, argomenti, primo verso, autori): mai una per elemento.</summary>
    public static async Task<List<ItemSummary>> Summaries(LimbasDb db, IReadOnlyList<CultureItem> items, CancellationToken ct)
    {
        if (items.Count == 0) return [];
        var ids = items.Select(i => i.Id).ToList();
        var languages = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
        var topics = (await db.CultureItemTopics.AsNoTracking().Where(t => ids.Contains(t.ItemId)).ToListAsync(ct))
            .GroupBy(t => t.ItemId).ToDictionary(g => g.Key, g => (IReadOnlyList<TopicRef>)g.OrderBy(t => CultureTopics.Order(t.Topic)).Select(t => new TopicRef(t.Topic, CultureTopics.Label(t.Topic))).ToList());
        var first = (await db.CultureLines.AsNoTracking().Where(l => ids.Contains(l.ItemId) && l.Position == 1 && (l.Role == CultureLineRoles.Verse || l.Role == CultureLineRoles.Riddle)).ToListAsync(ct))
            .GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.OrderBy(l => l.Role == CultureLineRoles.Verse ? 0 : 1).First());
        var authorIds = items.Where(i => i.AuthorId is not null).Select(i => i.AuthorId!.Value).Distinct().ToList();
        var authors = authorIds.Count == 0 ? [] : await db.CultureAuthors.AsNoTracking().Where(a => authorIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var submitters = await Submitters(db, items, ct);
        return items.Select(i => new ItemSummary(i.Id, i.Kind, i.Title, new CultureEndpoints.Language(i.LanguageCode, languages.GetValueOrDefault(i.LanguageCode, i.LanguageCode)), i.Place,
            topics.GetValueOrDefault(i.Id) ?? [], first.TryGetValue(i.Id, out var l) ? new CultureEndpoints.Pair(l.Text, l.Translation) : null,
            i.AuthorId is { } a && authors.TryGetValue(a, out var author) ? Ref(author) : null, InsertedByOf(i, submitters), new SourceLabel(Label(i)))).ToList();
    }

    public static AuthorRef Ref(CultureAuthor a) => new(a.Id, a.Name, a.Place, a.BornYear, a.DiedYear);

    /// <summary>«Chi era» esce solo con il permesso registrato (`ShowBio`); un autore vivo non espone altro che nome, paese e nascita.</summary>
    public static AuthorFull Full(CultureAuthor a) => new(a.Id, a.Name, a.Place, a.BornYear, a.BornApprox, a.DiedYear, a.ShowBio ? a.Bio : null, a.ShowBio ? a.BioBy : null);

    public static async Task<ItemsPage> Items(LimbasDb db, ItemFilter f, int offset, int limit, CancellationToken ct)
    {
        var all = Visible(db);
        var filtered = Apply(db, all, f);
        var total = await filtered.CountAsync(ct);
        var rows = await Newest(filtered).Skip(offset).Take(limit).ToListAsync(ct);
        var items = await Summaries(db, rows, ct);

        // Ogni faccetta conta con tutti i filtri tranne il proprio, così un menu non si svuota da solo.
        var languageNames = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
        var languages = (await Apply(db, all, f, "language").GroupBy(i => i.LanguageCode).Select(g => new { Code = g.Key, N = g.Count() }).ToListAsync(ct))
            .Select(x => new LanguageCount(x.Code, languageNames.GetValueOrDefault(x.Code, x.Code), x.N)).OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        var places = (await Apply(db, all, f, "place").Where(i => i.Place != null).GroupBy(i => i.Place!).Select(g => new { Name = g.Key, N = g.Count() }).ToListAsync(ct))
            .Select(x => new PlaceCount(x.Name, x.N)).OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        var forTopics = Apply(db, all, f, "topic").Select(i => i.Id);
        var topics = (await db.CultureItemTopics.AsNoTracking().Where(t => forTopics.Contains(t.ItemId)).GroupBy(t => t.Topic).Select(g => new { Key = g.Key, N = g.Count() }).ToListAsync(ct))
            .OrderBy(x => CultureTopics.Order(x.Key)).Select(x => new TopicCount(x.Key, CultureTopics.Label(x.Key), x.N)).ToList();
        return new ItemsPage(total, items, new ItemFacets(languages, places, topics));
    }

    /// <summary>Gli autori con almeno una poesia visibile.</summary>
    public static IQueryable<CultureAuthor> VisibleAuthors(LimbasDb db) =>
        db.CultureAuthors.AsNoTracking().Where(a => db.CultureItems.Any(i => i.AuthorId == a.Id && i.Active && i.Status == CultureStatus.Approved && i.Kind == CultureKinds.Poem));

    public static IQueryable<CultureAuthor> ApplyAuthors(LimbasDb db, IQueryable<CultureAuthor> q, string? language, string? place, string? folded, string? without = null)
    {
        if (language is not null && without != "language") q = q.Where(a => db.CultureItems.Any(i => i.AuthorId == a.Id && i.Active && i.Status == CultureStatus.Approved && i.Kind == CultureKinds.Poem && i.LanguageCode == language));
        if (place is not null && without != "place") q = q.Where(a => a.Place == place);
        if (folded is { Length: > 0 } text) q = q.Where(a => a.NameKey.Contains(text));
        return q;
    }

    public static async Task<AuthorsPage> Authors(LimbasDb db, string? language, string? place, string? folded, int offset, int limit, CancellationToken ct)
    {
        var all = VisibleAuthors(db);
        var filtered = ApplyAuthors(db, all, language, place, folded);
        var total = await filtered.CountAsync(ct);
        var page = await filtered.OrderBy(a => a.NameKey).ThenBy(a => a.PlaceKey).ThenBy(a => a.BornYear).Skip(offset).Take(limit).ToListAsync(ct);
        var ids = page.Select(a => a.Id).ToList();
        var languageNames = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
        var perLanguage = await db.CultureItems.AsNoTracking().Where(i => i.Active && i.Status == CultureStatus.Approved && i.Kind == CultureKinds.Poem && ids.Contains(i.AuthorId!.Value))
            .GroupBy(i => new { AuthorId = i.AuthorId!.Value, i.LanguageCode }).Select(g => new { g.Key.AuthorId, g.Key.LanguageCode, N = g.Count() }).ToListAsync(ct);
        var authors = page.Select(a =>
        {
            var mine = perLanguage.Where(x => x.AuthorId == a.Id).OrderBy(x => languageNames.GetValueOrDefault(x.LanguageCode, x.LanguageCode), StringComparer.Ordinal).ToList();
            return new AuthorSummary(a.Id, a.Name, a.Place, a.BornYear, a.BornApprox, a.DiedYear,
                mine.Select(x => new CultureEndpoints.Language(x.LanguageCode, languageNames.GetValueOrDefault(x.LanguageCode, x.LanguageCode))).ToList(), mine.Sum(x => x.N));
        }).ToList();

        var forLanguages = ApplyAuthors(db, all, language, place, folded, "language").Select(a => a.Id);
        var languages = (await db.CultureItems.AsNoTracking().Where(i => i.Active && i.Status == CultureStatus.Approved && i.Kind == CultureKinds.Poem && forLanguages.Contains(i.AuthorId!.Value))
                .Select(i => new { i.AuthorId, i.LanguageCode }).Distinct().ToListAsync(ct))
            .GroupBy(x => x.LanguageCode).Select(g => new LanguageCount(g.Key, languageNames.GetValueOrDefault(g.Key, g.Key), g.Count()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        var places = (await ApplyAuthors(db, all, language, place, folded, "place").GroupBy(a => a.Place).Select(g => new { Name = g.Key, N = g.Count() }).ToListAsync(ct))
            .Select(x => new PlaceCount(x.Name, x.N)).OrderByDescending(x => x.Count).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
        return new AuthorsPage(total, authors, new AuthorFacets(languages, places));
    }

    public static async Task<AuthorDetail?> Author(LimbasDb db, Guid id, CancellationToken ct)
    {
        var author = await VisibleAuthors(db).SingleOrDefaultAsync(a => a.Id == id, ct);
        if (author is null) return null;
        var poems = await Newest(Visible(db).Where(i => i.AuthorId == id && i.Kind == CultureKinds.Poem)).ToListAsync(ct);
        var summaries = await Summaries(db, poems, ct);
        var languages = summaries.Select(s => s.Language).DistinctBy(l => l.Code).OrderBy(l => l.Name, StringComparer.Ordinal).ToList();
        var homonyms = await VisibleAuthors(db).Where(a => a.NameKey == author.NameKey && a.Id != id).OrderBy(a => a.PlaceKey).ThenBy(a => a.BornYear).ToListAsync(ct);
        var full = Full(author);
        return new AuthorDetail(full.Id, full.Name, full.Place, full.Born, full.BornApprox, full.Died, full.Bio, full.BioBy, languages, summaries,
            homonyms.Select(a => new Homonym(a.Id, a.Name, a.Place, a.BornYear, a.DiedYear)).ToList());
    }
}
