// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Limbas.Domain;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Le chiavi di confronto: una funzione sola per l'indice degli autori, la ricerca e gli omonimi.</summary>
public class CultureKeysTests
{
    [Theory]
    [InlineData("Giuanne Esempiu", "giuanne esempiu")]
    [InlineData("  GIUANNE   Esèmpiu ", "giuanne esempiu")]
    [InlineData("Sennòre", "sennore")]
    [InlineData("Nùoro", "nuoro")]
    [InlineData("L’Alguer", "l'alguer")]
    [InlineData("Bitti  ", "bitti")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Fold_is_lowercase_without_accents_with_single_spaces(string? input, string expected) => Assert.Equal(expected, CultureKeys.Fold(input));

    [Fact]
    public void Fold_gives_the_same_result_for_composed_and_decomposed_accents() => Assert.Equal(CultureKeys.Fold("Nùoro"), CultureKeys.Fold("Nùoro"));

    [Fact]
    public void Search_text_has_one_folded_line_per_text_and_skips_empty_ones() =>
        Assert.Equal("su candelarju\nchi est naschidu su sennore.\ne nato", CultureKeys.Search("Su Candelarju", ["Chi est naschidu su Sennòre.", " ", "È nato"]));
}

/// <summary>Un'interrogazione = un comando al database: per contare che le rotte non ne fanno una per elemento.</summary>
public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;
    public int Count => _count;
    public void Reset() => Interlocked.Exchange(ref _count, 0);
    public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(System.Data.Common.DbCommand command, CommandEventData eventData,
        InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
    { Interlocked.Increment(ref _count); return base.ReaderExecutingAsync(command, eventData, result, cancellationToken); }
}

/// <summary>Sezioni, ricerca, autori e schede delle figure. Tutti i dati sono [ESEMPIO]: nessun testo o persona vera.</summary>
[Collection("pg-cultura")]
public class CulturaSezioniTests : IDisposable
{
    private readonly PostgresFixture _pg;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly CommandCounter _counter = new();
    private readonly string _dir;
    private int _file;
    private const string Image = "https://esempio.invalid/pagina";

    public CulturaSezioniTests(PostgresFixture pg)
    {
        _pg = pg;
        using (var db = pg.NewDb()) db.Database.ExecuteSqlRaw("TRUNCATE limbas.culture_lines, limbas.culture_items, limbas.culture_authors CASCADE");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = "http://limbas.localhost",
                ["RateLimits:PublicPerMinute"] = "100000", ["Public:CacheSeconds"] = "0",
            }));
            b.ConfigureServices(s => s.ConfigureDbContext<LimbasDb>(o => o.AddInterceptors(_counter)));
        });
        _dir = Path.Combine(Path.GetTempPath(), "cultura-sez-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { _factory.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    // ---- aiuti -----------------------------------------------------------------------------

    private static JsonObject Author(string name = "[ESEMPIO] Giuanne Esempiu", string place = "Bitti", int born = 1921, int? died = 1998, string? bio = null, string? by = null, bool? approx = null)
    {
        var a = new JsonObject { ["nome"] = name, ["paese"] = place, ["nato"] = born };
        if (died is not null) a["morto"] = died;
        if (bio is not null) a["chiEra"] = bio;
        if (by is not null) a["raccontatoDa"] = by;
        if (approx is not null) a["natoCirca"] = approx;
        return a;
    }

    private static JsonArray Verses(params string[] texts) =>
        new(texts.Select(t => (JsonNode)new JsonArray(t, "[ESEMPIO] " + t)).ToArray());

    private static JsonObject Base(string id, string kind, string title, string language = "nuorese", string? place = "Nuoro", bool verified = true, int page = 1)
    {
        var o = new JsonObject { ["id"] = id, ["tipo"] = kind, ["titolo"] = title, ["lingua"] = language, ["fonte"] = new JsonObject { ["pagina"] = page, ["immagine"] = Image }, ["verificato"] = verified };
        if (place is not null) o["paese"] = place;
        return o;
    }

    private static JsonObject Poem(string id, string title = "[ESEMPIO] Poesia", JsonObject? author = null, string language = "nuorese", string? place = "Nuoro",
        string[]? topics = null, string[]? verses = null, bool verified = true)
    {
        var o = Base(id, "poesia", title, language, place, verified);
        o["autore"] = author ?? Author();
        o["versi"] = Verses(verses ?? ["[ESEMPIO] primo verso", "[ESEMPIO] secondo verso"]);
        if (topics is not null) o["argomenti"] = new JsonArray(topics.Select(t => (JsonNode)t).ToArray());
        return o;
    }

    private static JsonObject Rhyme(string id, string title = "[ESEMPIO] Filastrocca", string kind = "filastrocca", string language = "nuorese", string? place = "Nuoro", string[]? topics = null)
    {
        var o = Base(id, kind, title, language, place);
        o["versi"] = Verses("[ESEMPIO] verso uno", "[ESEMPIO] verso due");
        if (topics is not null) o["argomenti"] = new JsonArray(topics.Select(t => (JsonNode)t).ToArray());
        return o;
    }

    private static JsonObject Curiosity(string id, JsonNode? figures, string title = "[ESEMPIO] Curiosità")
    {
        var o = Base(id, "curiosita", title);
        o["introduzione"] = "[ESEMPIO] introduzione";
        if (figures is not null) o["figure"] = figures;
        return o;
    }

    private string File(params JsonObject[] elements) => File($"f{++_file}.json", elements);

    /// <summary>Scrive (o riscrive) un file con quel nome: lo stesso nome = lo stesso file del caricamento precedente.</summary>
    private string File(string name, params JsonObject[] elements)
    {
        var doc = new JsonObject
        {
            ["fonte"] = new JsonObject { ["autore"] = "[ESEMPIO] Raccolta", ["opera"] = "[ESEMPIO] Opera", ["anno"] = 1894, ["licenza"] = "pubblico dominio" },
            ["elementi"] = new JsonArray(elements.Select(e => (JsonNode)e).ToArray()),
        };
        var path = Path.Combine(_dir, name);
        System.IO.File.WriteAllText(path, doc.ToJsonString());
        return path;
    }

    private async Task<CultureLoader.Result> Load(string path)
    {
        await using var db = _pg.NewDb();
        return await new CultureLoader(db, TimeProvider.System).LoadAsync(path);
    }

    private async Task<CultureLoader.Result> Load(params JsonObject[] elements) => await Load(File(elements));

    private HttpClient Client() => _factory.CreateClient();
    private async Task<JsonElement> Get(string url)
    {
        var r = await Client().GetAsync(url);
        Assert.True(r.IsSuccessStatusCode, $"{url} → {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }
    private async Task<JsonElement> Items(string query) => await Get("/v1/culture/items?" + query);
    private static string[] Ids(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!).ToArray();
    private static string[] Names(JsonElement facet) => facet.EnumerateArray().Select(f => f.TryGetProperty("code", out var c) ? c.GetString()! : f.TryGetProperty("key", out var k) ? k.GetString()! : f.GetProperty("name").GetString()!).ToArray();
    private int AuthorCount() { using var db = _pg.NewDb(); return db.CultureAuthors.Count(); }
    private async Task<Guid> AuthorId(string name) { await using var db = _pg.NewDb(); return await db.CultureAuthors.Where(a => a.Name == name).Select(a => a.Id).FirstAsync(); }

    // ---- autori: chi è lo stesso -----------------------------------------------------------

    [Fact]
    public async Task L_import_non_controlla_paese_e_lingua_e_carica_come_prima()
    {
        // Il seed non si tocca: una riga con un paese di un'altra lingua entra lo stesso.
        var r = await Load(Rhyme("paese-lingua-1", language: "sdc", place: "Nuoro"));
        Assert.Equal(1, r.Added);
        Assert.Empty(r.Ignored);
    }

    [Fact]
    public async Task The_same_name_place_and_birth_year_is_one_author_even_with_other_case_and_accents()
    {
        var r = await Load(Poem("p1", author: Author("[ESEMPIO] Giuanne Esèmpiu", "Bìtti", 1921)), Poem("p2", author: Author("[ESEMPIO] GIUANNE ESEMPIU", " bitti ", 1921)));
        Assert.Equal(2, r.Added);
        Assert.Equal(1, r.AuthorsAdded);
        Assert.Equal(1, AuthorCount());
        using var db = _pg.NewDb();
        Assert.Single(db.CultureItems.Select(i => i.AuthorId).Distinct());
    }

    [Theory]
    [InlineData("[ESEMPIO] Giuanne Altru", "Bitti", 1921)]       // un altro nome
    [InlineData("[ESEMPIO] Giuanne Esempiu", "Orune", 1921)]     // un altro paese
    [InlineData("[ESEMPIO] Giuanne Esempiu", "Bitti", 1922)]     // un altro anno
    public async Task One_different_field_is_another_author(string name, string place, int born)
    {
        var r = await Load(Poem("p1"), Poem("p2", author: Author(name, place, born, died: null)));
        Assert.Equal(2, r.AuthorsAdded);
        Assert.Equal(2, AuthorCount());
    }

    [Fact]
    public async Task Reloading_never_duplicates_or_moves_an_author_and_changes_nothing()
    {
        var path = File(Poem("p1", topics: ["natura"]), Poem("p2", author: Author("[ESEMPIO] Altra Persona", "Orune", 1950, died: null)));
        await Load(path);
        List<(Guid Id, string Key, DateTimeOffset Up)> Snapshot() { using var db = _pg.NewDb(); return db.CultureAuthors.AsNoTracking().OrderBy(a => a.NameKey).AsEnumerable().Select(a => (a.Id, a.NameKey, a.UpdatedAt)).ToList(); }
        var before = Snapshot();
        var again = await Load(path);
        Assert.Equal((0, 0, 2, 0, 0), (again.Added, again.Updated, again.Unchanged, again.SwitchedOff, again.AuthorsAdded));
        Assert.Equal(before, Snapshot());
        using var db = _pg.NewDb();
        Assert.Equal(1, db.CultureItemTopics.Count());
    }

    [Fact]
    public async Task An_author_already_in_the_database_is_found_not_created_again()
    {
        await Load(File("uno.json", Poem("p1")));
        var id = await AuthorId("[ESEMPIO] Giuanne Esempiu");
        var r = await Load(File("uno.json", Poem("p1"), Poem("p3", author: Author("[ESEMPIO] giuanne esempiu", "BITTI", 1921))));
        Assert.Equal(0, r.AuthorsAdded);
        Assert.Equal(1, AuthorCount());
        Assert.Equal(id, await AuthorId("[ESEMPIO] Giuanne Esempiu"));
    }

    [Fact]
    public async Task The_database_itself_refuses_a_second_author_with_the_same_key()
    {
        await Load(Poem("p1"));
        await using var db = _pg.NewDb();
        db.CultureAuthors.Add(new CultureAuthor { Id = Guid.NewGuid(), Name = "x", Place = "y", BornYear = 1921, NameKey = CultureKeys.Name("[ESEMPIO] Giuanne Esempiu"), PlaceKey = CultureKeys.Place("Bitti"), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ---- il caricamento: forme severe --------------------------------------------------------

    public static IEnumerable<object[]> BadFiles()
    {
        JsonObject P(Action<JsonObject> change) { var p = Poem("p1"); change(p); return p; }
        yield return ["poesia senza autore", P(p => p.Remove("autore"))];
        yield return ["autore senza paese", P(p => ((JsonObject)p["autore"]!).Remove("paese"))];
        yield return ["autore senza anno di nascita", P(p => ((JsonObject)p["autore"]!).Remove("nato"))];
        yield return ["morto prima di nato", P(p => ((JsonObject)p["autore"]!)["morto"] = 1900)];
        yield return ["campo dell'autore sconosciuto", P(p => ((JsonObject)p["autore"]!)["soprannome"] = "x")];
        yield return ["raccontatoDa senza chiEra", P(p => ((JsonObject)p["autore"]!)["raccontatoDa"] = "Anna")];
        yield return ["chiEra vuoto", P(p => ((JsonObject)p["autore"]!)["chiEra"] = "  ")];
        yield return ["anno nel futuro", P(p => ((JsonObject)p["autore"]!)["nato"] = 2999)];
        yield return ["argomento fuori elenco", P(p => p["argomenti"] = new JsonArray("calcio"))];
        yield return ["quattro argomenti", P(p => p["argomenti"] = new JsonArray("natura", "amore", "nostalgia", "fede-feste"))];
        yield return ["argomento doppio", P(p => p["argomenti"] = new JsonArray("natura", "natura"))];
        yield return ["id riservato", P(p => p["id"] = "items")];
        yield return ["id riservato 2", P(p => p["id"] = "authors")];
        var rhymeWithAuthor = Rhyme("f1"); rhymeWithAuthor["autore"] = Author();
        yield return ["autore su una filastrocca", rhymeWithAuthor];
        var riddles = Base("i1", "indovinelli", "[ESEMPIO] Indovinelli");
        riddles["voci"] = new JsonArray(new JsonObject { ["domanda"] = "d", ["italiano"] = "i", ["risposta"] = "r", ["rispostaItaliano"] = "ri" });
        riddles["argomenti"] = new JsonArray("natura");
        yield return ["argomenti su indovinelli", riddles];
        yield return ["poesia senza versi", P(p => p.Remove("versi"))];
    }

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task A_wrong_shape_stops_everything_and_writes_nothing(string why, JsonObject element)
    {
        _ = why;
        var good = Poem("buona", author: Author("[ESEMPIO] Altra Persona", "Orune", 1950, died: null));
        await Assert.ThrowsAsync<SourceException>(() => Load(good, element));
        using var db = _pg.NewDb();
        Assert.Equal(0, db.CultureItems.Count());
        Assert.Equal(0, db.CultureAuthors.Count());
    }

    [Fact]
    public async Task The_same_author_written_twice_with_different_data_stops_everything()
    {
        await Assert.ThrowsAsync<SourceException>(() => Load(Poem("p1", author: Author(died: 1990)), Poem("p2", author: Author(died: 1998))));
        Assert.Equal(0, AuthorCount());
    }

    [Fact]
    public async Task A_poem_without_a_source_or_not_verified_is_ignored_and_counted_and_its_author_is_not_created()
    {
        var noSource = Poem("senza-fonte", author: Author("[ESEMPIO] Solo Qui", "Orune", 1930));
        ((JsonObject)noSource["fonte"]!).Remove("immagine");
        var unverified = Poem("non-verificata", author: Author("[ESEMPIO] Anche Qui", "Orune", 1931), verified: false);
        var r = await Load(Poem("buona"), noSource, unverified);
        Assert.Equal(1, r.Added);
        Assert.Equal(new[] { "non verificato", "senza fonte" }, r.Ignored.Select(i => i.Reason).OrderBy(x => x));
        Assert.Equal(1, r.AuthorsAdded);
        Assert.Equal(1, AuthorCount());
    }

    [Fact]
    public async Task A_figure_with_an_empty_string_an_unknown_key_or_half_a_quote_stops_everything()
    {
        JsonNode Figure(Action<JsonObject> change) { var f = new JsonObject { ["nome"] = "[ESEMPIO] Uno", ["riga"] = "[ESEMPIO] riga" }; change(f); return new JsonArray(f); }
        await Assert.ThrowsAsync<SourceException>(() => Load(Curiosity("c1", Figure(f => f["comera"] = ""))));
        await Assert.ThrowsAsync<SourceException>(() => Load(Curiosity("c1", Figure(f => f["comerà"] = "refuso"))));
        await Assert.ThrowsAsync<SourceException>(() => Load(Curiosity("c1", Figure(f => f["passo"] = new JsonObject { ["testo"] = "x", ["pagina"] = 3 }))));
        await Assert.ThrowsAsync<SourceException>(() => Load(Curiosity("c1", Figure(f => f["passo"] = new JsonObject { ["testo"] = "x", ["pagina"] = 3, ["immagine"] = "javascript:alert(1)" }))));
        await Assert.ThrowsAsync<SourceException>(() => Load(Curiosity("c1", Figure(f => f["parole"] = new JsonArray(new JsonObject { ["parola"] = "x", ["lingua"] = "klingon" })))));
        await Assert.ThrowsAsync<SourceException>(() => Load(Curiosity("c1", new JsonArray(new JsonObject { ["nome"] = "A", ["riga"] = "r" }, new JsonObject { ["nome"] = "a", ["riga"] = "r" }))));
        using var db = _pg.NewDb();
        Assert.Equal(0, db.CultureItems.Count());
    }

    // ---- /items: sezioni, filtri, faccette ----------------------------------------------------

    private async Task LoadMixed() => await Load(
        Poem("po-nu-1", "[ESEMPIO] Il grano", topics: ["natura", "lavoro-campagna"], place: "Bitti"),
        Poem("po-nu-2", "[ESEMPIO] La sera", author: Author("[ESEMPIO] Altra Persona", "Orune", 1950, died: null), topics: ["nostalgia"], place: "Orune"),
        Poem("po-sd-1", "[ESEMPIO] Lu mari", author: Author("[ESEMPIO] Terza Persona", "Sassari", 1900, died: 1970), language: "sdc", topics: ["natura"], place: "Sassari"),
        Rhyme("fi-1", "[ESEMPIO] Prima", topics: ["casa-famiglia"]),
        Rhyme("fi-2", "[ESEMPIO] Seconda", "canto", "sdc", "Sassari"),
        Rhyme("fi-3", "[ESEMPIO] Terza", "ninna-nanna"));

    [Fact]
    public async Task Section_is_required_and_known_and_kind_only_belongs_to_the_rhymes()
    {
        await LoadMixed();
        foreach (var (url, error) in new[]
        {
            ("/v1/culture/items", "invalid_section"), ("/v1/culture/items?section=altro", "invalid_section"),
            ("/v1/culture/items?section=poesie&kind=canto", "invalid_kind"), ("/v1/culture/items?section=filastrocche&kind=poesia", "invalid_kind"),
            ("/v1/culture/items?section=poesie&topic=calcio", "invalid_topic"), ("/v1/culture/items?section=poesie&author=non-un-id", "invalid_author"),
        })
        {
            var r = await Client().GetAsync(url);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal(error, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
            Assert.Null(r.Headers.CacheControl?.MaxAge);        // un errore non entra in cache
        }
    }

    [Fact]
    public async Task Each_section_lists_only_its_own_kinds_newest_first_and_the_kind_filter_narrows_the_rhymes()
    {
        await LoadMixed();
        Assert.Equal(new[] { "po-sd-1", "po-nu-2", "po-nu-1" }, Ids(await Items("section=poesie")));
        Assert.Equal(new[] { "fi-3", "fi-2", "fi-1" }, Ids(await Items("section=filastrocche")));
        Assert.Equal(new[] { "fi-2" }, Ids(await Items("section=filastrocche&kind=canto")));
        Assert.Equal(new[] { "fi-3" }, Ids(await Items("section=filastrocche&kind=ninna-nanna")));
        Assert.Empty(Ids(await Items("section=indovinelli")));
        Assert.Equal(3, (await Items("section=poesie")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Filters_work_one_at_a_time_and_together()
    {
        await LoadMixed();
        Assert.Equal(new[] { "po-nu-2", "po-nu-1" }, Ids(await Items("section=poesie&language=nuorese")));
        Assert.Equal(new[] { "po-sd-1" }, Ids(await Items("section=poesie&place=Sassari")));
        Assert.Equal(new[] { "po-sd-1", "po-nu-1" }, Ids(await Items("section=poesie&topic=natura")));
        Assert.Equal(new[] { "po-nu-1" }, Ids(await Items("section=poesie&language=nuorese&topic=natura")));
        Assert.Empty(Ids(await Items("section=poesie&language=sdc&topic=nostalgia")));
        var author = await AuthorId("[ESEMPIO] Terza Persona");
        Assert.Equal(new[] { "po-sd-1" }, Ids(await Items($"section=poesie&author={author}")));
        Assert.Empty(Ids(await Items($"section=poesie&author={Guid.NewGuid()}")));
        Assert.Equal(new[] { "fi-1" }, Ids(await Items("section=filastrocche&topic=casa-famiglia")));
    }

    [Fact]
    public async Task Facets_count_with_the_other_filters_but_not_their_own_and_show_only_values_that_exist()
    {
        await LoadMixed();
        var all = await Items("section=poesie");
        Assert.Equal(new[] { "nuorese", "sdc" }, Names(all.GetProperty("facets").GetProperty("languages")));
        Assert.Equal(new[] { "natura", "nostalgia", "lavoro-campagna" }.OrderBy(x => CultureTopics.Order(x)), Names(all.GetProperty("facets").GetProperty("topics")));
        Assert.Equal(new[] { "Bitti", "Orune", "Sassari" }, Names(all.GetProperty("facets").GetProperty("places")).OrderBy(x => x));

        // Con la lingua scelta la faccetta della lingua resta completa (non si svuota da sola), le altre si restringono.
        var sdc = await Items("section=poesie&language=sdc");
        Assert.Equal(new[] { "nuorese", "sdc" }, Names(sdc.GetProperty("facets").GetProperty("languages")));
        Assert.Equal(new[] { "Sassari" }, Names(sdc.GetProperty("facets").GetProperty("places")));
        Assert.Equal(new[] { "natura" }, Names(sdc.GetProperty("facets").GetProperty("topics")));
        Assert.Equal(1, sdc.GetProperty("total").GetInt32());

        // L'argomento scelto: i suoi valori restano tutti, le lingue si restringono.
        var nostalgia = await Items("section=poesie&topic=nostalgia");
        Assert.Equal(new[] { "nuorese" }, Names(nostalgia.GetProperty("facets").GetProperty("languages")));
        Assert.Equal(3, nostalgia.GetProperty("facets").GetProperty("topics").GetArrayLength());

        // Filtri combinati: ognuno vede gli altri due.
        var both = await Items("section=poesie&language=nuorese&topic=natura");
        Assert.Equal(new[] { "nuorese", "sdc" }, Names(both.GetProperty("facets").GetProperty("languages")));      // sdc ha «natura»
        Assert.Equal(new[] { "natura", "nostalgia", "lavoro-campagna" }.OrderBy(x => CultureTopics.Order(x)), Names(both.GetProperty("facets").GetProperty("topics")));
        var counts = both.GetProperty("facets").GetProperty("languages").EnumerateArray().ToDictionary(f => f.GetProperty("code").GetString()!, f => f.GetProperty("count").GetInt32());
        Assert.Equal(1, counts["sdc"]);
        Assert.Equal(1, counts["nuorese"]);
    }

    [Fact]
    public async Task Pagination_has_defaults_a_maximum_and_a_total()
    {
        await Load(Enumerable.Range(1, 60).Select(n => Poem($"p{n:00}", $"[ESEMPIO] Poesia {n}")).ToArray());
        var first = await Items("section=poesie");
        Assert.Equal(60, first.GetProperty("total").GetInt32());
        Assert.Equal(20, Ids(first).Length);
        Assert.Equal(50, Ids(await Items("section=poesie&limit=500")).Length);
        Assert.Equal(20, Ids(await Items("section=poesie&limit=0")).Length);
        var next = Ids(await Items("section=poesie&offset=20&limit=20"));
        Assert.Empty(next.Intersect(Ids(first)));
        Assert.Equal(10, Ids(await Items("section=poesie&offset=50")).Length);
        Assert.Equal(20, Ids(await Items("section=poesie&offset=-5")).Length);
        Assert.Empty(Ids(await Items("section=poesie&offset=1000")));
    }

    [Fact]
    public async Task The_summary_has_language_place_topics_first_verse_author_and_source_and_nulls_are_written_as_null()
    {
        await Load(Poem("p1", "[ESEMPIO] Il grano", topics: ["lavoro-campagna", "natura"], place: "Bitti", verses: ["[ESEMPIO] primo", "[ESEMPIO] secondo"]));
        var item = (await Items("section=poesie")).GetProperty("items")[0];
        Assert.Equal("poesia", item.GetProperty("kind").GetString());
        Assert.Equal("Sardo nuorese", item.GetProperty("language").GetProperty("name").GetString());
        Assert.Equal("Bitti", item.GetProperty("place").GetString());
        Assert.Equal(new[] { "natura", "lavoro-campagna" }, item.GetProperty("topics").EnumerateArray().Select(t => t.GetProperty("key").GetString()));
        Assert.Equal("Natura", item.GetProperty("topics")[0].GetProperty("label").GetString());
        Assert.Equal("[ESEMPIO] primo", item.GetProperty("firstVerse").GetProperty("text").GetString());
        Assert.Equal("[ESEMPIO] [ESEMPIO] primo", item.GetProperty("firstVerse").GetProperty("translation").GetString());
        Assert.Equal(1998, item.GetProperty("author").GetProperty("died").GetInt32());
        Assert.Equal(1921, item.GetProperty("author").GetProperty("born").GetInt32());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("insertedBy").ValueKind);
        Assert.Equal("[ESEMPIO] Raccolta, 1894, p. 1", item.GetProperty("source").GetProperty("label").GetString());
    }

    // ---- ricerca -------------------------------------------------------------------------------

    [Fact]
    public async Task Search_ignores_case_and_accents_and_looks_in_title_verses_translation_and_author_name()
    {
        await Load(Poem("p1", "[ESEMPIO] Su Sennòre", verses: ["Chi est naschidu su Sennòre", "[ESEMPIO] altro"]),
            Poem("p2", "[ESEMPIO] Altro", author: Author("[ESEMPIO] Zèfiro Rossi", "Orune", 1950, died: null)));
        Assert.Equal(new[] { "p1" }, Ids(await Items("section=poesie&q=sennore")));                 // titolo e versi, senza accenti
        Assert.Equal(new[] { "p1" }, Ids(await Items("section=poesie&q=NASCHIDU")));
        Assert.Equal(new[] { "p1", "p2" }.OrderBy(x => x), Ids(await Items("section=poesie&q=%5BESEMPIO%5D")).OrderBy(x => x));   // la traduzione
        Assert.Equal(new[] { "p2" }, Ids(await Items("section=poesie&q=zefiro")));                  // nome dell'autore
        Assert.Equal(new[] { "p2" }, Ids(await Items("section=poesie&q=%20ZÈFIRO%20%20rossi%20")));
        Assert.Empty(Ids(await Items("section=poesie&q=introvabile")));
        Assert.Equal(2, Ids(await Items("section=poesie&q=")).Length);
    }

    [Theory]
    [InlineData("(")]
    [InlineData(".*")]
    [InlineData("[a-z]+")]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("\\")]
    [InlineData("'; DROP TABLE limbas.culture_items; --")]
    public async Task What_the_user_types_is_never_a_pattern(string q)
    {
        await Load(Poem("p1", "[ESEMPIO] Titolo normale"));
        var page = await Items("section=poesie&q=" + Uri.EscapeDataString(q));
        Assert.Equal(0, page.GetProperty("total").GetInt32());
        Assert.Equal(1, (await Items("section=poesie")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_query_of_sixty_characters_is_fine_and_sixty_one_is_a_400()
    {
        await Load(Poem("p1"));
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync("/v1/culture/items?section=poesie&q=" + new string('a', 60))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync("/v1/culture/items?section=poesie&q=" + new string('a', 60) + "%20%20")).StatusCode);   // gli spazi ai lati non contano
        var r = await Client().GetAsync("/v1/culture/items?section=poesie&q=" + new string('a', 61));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("q_too_long", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Client().GetAsync("/v1/culture/authors?q=" + new string('a', 61))).StatusCode);
    }

    // ---- elementi spenti ----------------------------------------------------------------------

    [Fact]
    public async Task A_switched_off_element_disappears_from_everything_and_so_does_an_author_without_visible_poems()
    {
        var path = File("principale.json", Poem("resta"), Poem("va-via", author: Author("[ESEMPIO] Solo Lui", "Orune", 1930, died: null), topics: ["amore"]), Rhyme("filastrocca-1", topics: ["amore"]));
        await Load(path);
        var onlyHim = await AuthorId("[ESEMPIO] Solo Lui");
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync($"/v1/culture/authors/{onlyHim}")).StatusCode);
        await Load(File("altro.json", Poem("altra-poesia", author: Author("[ESEMPIO] Un Altro", "Orune", 1940))));      // un altro file non spegne niente
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync($"/v1/culture/authors/{onlyHim}")).StatusCode);
        // Lo stesso file senza l'elemento: si spegne.
        var r = await Load(File("principale.json", Poem("resta"), Rhyme("filastrocca-1", topics: ["amore"])));
        Assert.Equal(1, r.SwitchedOff);

        Assert.Equal(new[] { "altra-poesia", "resta" }.OrderBy(x => x), Ids(await Items("section=poesie")).OrderBy(x => x));
        Assert.Equal(2, (await Items("section=poesie")).GetProperty("total").GetInt32());
        Assert.Equal(new[] { "amore" }, Names((await Items("section=filastrocche")).GetProperty("facets").GetProperty("topics")));
        Assert.Empty(Names((await Items("section=poesie")).GetProperty("facets").GetProperty("topics")));
        Assert.Empty(Ids(await Items("section=poesie&topic=amore")));
        Assert.Empty(Ids(await Items("section=poesie&q=lui")));
        Assert.Equal(2, (await Get("/v1/culture/authors")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync($"/v1/culture/authors/{onlyHim}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/va-via")).StatusCode);
        var overview = await Get("/v1/culture");
        Assert.Equal(2, overview.GetProperty("sections").GetProperty("poesie").GetInt32());
        Assert.DoesNotContain("va-via", overview.GetProperty("teasers").GetRawText());
        // L'autore c'è ancora nel database: mai cancellato.
        Assert.Equal(3, AuthorCount());
    }

    [Fact]
    public async Task Switching_an_element_off_by_hand_also_hides_it_from_the_author_page()
    {
        await Load(Poem("p1"), Poem("p2"));
        var id = await AuthorId("[ESEMPIO] Giuanne Esempiu");
        using (var db = _pg.NewDb()) await db.CultureItems.Where(i => i.Id == "p2").ExecuteUpdateAsync(u => u.SetProperty(i => i.Active, false));
        var author = await Get($"/v1/culture/authors/{id}");
        Assert.Equal(new[] { "p1" }, author.GetProperty("poems").EnumerateArray().Select(p => p.GetProperty("id").GetString()));
        Assert.Equal(1, (await Get("/v1/culture/authors")).GetProperty("authors")[0].GetProperty("poemCount").GetInt32());
    }

    // ---- autori -------------------------------------------------------------------------------

    [Fact]
    public async Task The_authors_list_is_alphabetical_with_counts_languages_and_facets_and_filters()
    {
        await Load(
            Poem("a1", author: Author("[ESEMPIO] Bruno B", "Orune", 1950, died: null)),
            Poem("a2", author: Author("[ESEMPIO] Bruno B", "Orune", 1950, died: null), language: "sdc"),
            Poem("b1", author: Author("[ESEMPIO] Anna A", "Bitti", 1921)),
            Poem("c1", author: Author("[ESEMPIO] Anna A", "Bitti", 1900, died: 1960), language: "sdc"),
            Rhyme("fi-1"));
        var all = await Get("/v1/culture/authors");
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        var rows = all.GetProperty("authors").EnumerateArray().ToList();
        Assert.Equal(new[] { "[ESEMPIO] Anna A", "[ESEMPIO] Anna A", "[ESEMPIO] Bruno B" }, rows.Select(a => a.GetProperty("name").GetString()));
        Assert.Equal(new[] { 1900, 1921, 1950 }, rows.Select(a => a.GetProperty("born").GetInt32()));       // stesso nome e paese: per anno
        var bruno = rows[2];
        Assert.Equal(2, bruno.GetProperty("poemCount").GetInt32());
        Assert.Equal(new[] { "sdc", "nuorese" }.OrderBy(x => x), bruno.GetProperty("languages").EnumerateArray().Select(l => l.GetProperty("code").GetString()!).OrderBy(x => x));
        Assert.Equal(JsonValueKind.Null, bruno.GetProperty("died").ValueKind);
        Assert.Equal(new[] { "Bitti", "Orune" }, Names(all.GetProperty("facets").GetProperty("places")).OrderBy(x => x));

        Assert.Equal(1, (await Get("/v1/culture/authors?language=sdc&place=Orune")).GetProperty("total").GetInt32());
        var byLanguage = await Get("/v1/culture/authors?language=sdc");
        Assert.Equal(2, byLanguage.GetProperty("total").GetInt32());
        Assert.Equal(new[] { "nuorese", "sdc" }, Names(byLanguage.GetProperty("facets").GetProperty("languages")).OrderBy(x => x));       // la faccetta non si svuota da sola
        Assert.Equal(1, (await Get("/v1/culture/authors?q=BRUNO")).GetProperty("total").GetInt32());
        Assert.Equal(2, (await Get("/v1/culture/authors?q=%20anna")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await Get("/v1/culture/authors?q=.*")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Get("/v1/culture/authors?limit=1&offset=2")).GetProperty("authors").GetArrayLength());
    }

    [Fact]
    public async Task The_author_page_has_poems_languages_and_homonyms_that_have_visible_poems()
    {
        await Load(
            Poem("p1", author: Author("[ESEMPIO] Anna Esempiu", "Bitti", 1921, bio: "[ESEMPIO] Faceva la sarta.", by: "[ESEMPIO] Lucia, sua nipote")),
            Poem("p2", author: Author("[ESEMPIO] Anna Esempiu", "Bitti", 1921), language: "sdc"),
            Poem("p3", author: Author("[ESEMPIO] ANNA ESEMPIU", "Orune", 1950, died: null)),
            Poem("p4", author: Author("[ESEMPIO] Anna Esempiu", "Nuoro", 1880, died: 1940), verified: false));
        var id = await AuthorId("[ESEMPIO] Anna Esempiu");
        var page = await Get($"/v1/culture/authors/{id}");
        Assert.Equal(new[] { "p2", "p1" }, page.GetProperty("poems").EnumerateArray().Select(p => p.GetProperty("id").GetString()));
        Assert.Equal(new[] { "nuorese", "sdc" }, page.GetProperty("languages").EnumerateArray().Select(l => l.GetProperty("code").GetString()!).OrderBy(x => x));
        Assert.Equal("[ESEMPIO] Faceva la sarta.", page.GetProperty("bio").GetString());
        Assert.Equal("[ESEMPIO] Lucia, sua nipote", page.GetProperty("bioBy").GetString());
        var homonym = Assert.Single(page.GetProperty("homonyms").EnumerateArray());        // quello con la sola poesia non verificata non c'è
        Assert.Equal("Orune", homonym.GetProperty("place").GetString());
        Assert.Equal(1950, homonym.GetProperty("born").GetInt32());
        Assert.Equal(JsonValueKind.Null, homonym.GetProperty("died").ValueKind);
    }

    [Fact]
    public async Task A_living_author_shows_only_name_place_and_birth_and_the_bio_only_with_the_permission()
    {
        await Load(Poem("p1", author: Author("[ESEMPIO] Vivo Vivente", "Orune", 1960, died: null, bio: "[ESEMPIO] Scrive di sera.", by: "[ESEMPIO] Sua figlia")));
        var id = await AuthorId("[ESEMPIO] Vivo Vivente");
        var page = await Get($"/v1/culture/authors/{id}");
        Assert.Equal("[ESEMPIO] Scrive di sera.", page.GetProperty("bio").GetString());         // permesso di default per gli autori dei file
        Assert.Equal(JsonValueKind.Null, page.GetProperty("died").ValueKind);

        using (var db = _pg.NewDb()) await db.CultureAuthors.Where(a => a.Id == id).ExecuteUpdateAsync(u => u.SetProperty(a => a.ShowBio, false));
        page = await Get($"/v1/culture/authors/{id}");
        Assert.Equal(JsonValueKind.Null, page.GetProperty("bio").ValueKind);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("bioBy").ValueKind);
        var raw = (await Client().GetStringAsync($"/v1/culture/authors/{id}")) + await Client().GetStringAsync("/v1/culture/authors") + await Client().GetStringAsync("/v1/culture/items?section=poesie")
            + await Client().GetStringAsync("/v1/culture/p1");
        Assert.DoesNotContain("Scrive di sera", raw);
        Assert.DoesNotContain("Sua figlia", raw);
        // Nel dettaglio della poesia vale lo stesso.
        Assert.Equal(JsonValueKind.Null, (await Get("/v1/culture/p1")).GetProperty("author").GetProperty("bio").ValueKind);
    }

    [Fact]
    public async Task Unknown_authors_malformed_ids_and_authors_without_visible_poems_all_get_the_same_404()
    {
        await Load(Poem("p1", verified: true), Poem("fuori", author: Author("[ESEMPIO] Senza Poesie", "Orune", 1930), verified: false));
        using (var db = _pg.NewDb())
        {
            db.CultureAuthors.Add(new CultureAuthor { Id = Guid.Parse("00000000-0000-0000-0000-0000000000aa"), Name = "[ESEMPIO] Orfano", Place = "Orune", BornYear = 1900, NameKey = "orfano", PlaceKey = "orune", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var bodies = new List<string>();
        foreach (var url in new[] { $"/v1/culture/authors/{Guid.NewGuid()}", "/v1/culture/authors/00000000-0000-0000-0000-0000000000aa", "/v1/culture/authors/non-un-id", "/v1/culture/authors/%20" })
        {
            var r = await Client().GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            bodies.Add(await r.Content.ReadAsStringAsync());
        }
        Assert.Single(bodies.Distinct());
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/non-c-e")).StatusCode);
    }

    // ---- il dettaglio -------------------------------------------------------------------------

    [Fact]
    public async Task A_poem_detail_has_author_and_topics_and_others_have_no_author()
    {
        await Load(Poem("p1", topics: ["amore", "natura"], author: Author(bio: "[ESEMPIO] Pastore.")), Rhyme("f1", topics: ["fede-feste"]));
        var poem = await Get("/v1/culture/p1");
        Assert.Equal("poesia", poem.GetProperty("kind").GetString());
        Assert.Equal(new[] { "natura", "amore" }, poem.GetProperty("topics").EnumerateArray().Select(t => t.GetProperty("key").GetString()));
        var author = poem.GetProperty("author");
        Assert.Equal("[ESEMPIO] Pastore.", author.GetProperty("bio").GetString());
        Assert.Equal(1921, author.GetProperty("born").GetInt32());
        Assert.False(author.GetProperty("bornApprox").GetBoolean());
        Assert.Equal(2, poem.GetProperty("verses").GetArrayLength());
        Assert.Equal(0, poem.GetProperty("figures").GetArrayLength());
        var rhyme = await Get("/v1/culture/f1");
        Assert.Equal(JsonValueKind.Null, rhyme.GetProperty("author").ValueKind);
        Assert.Equal("fede-feste", rhyme.GetProperty("topics")[0].GetProperty("key").GetString());
    }

    [Fact]
    public async Task Approximate_birth_year_is_kept_and_shown()
    {
        await Load(Poem("p1", author: Author(approx: true)));
        Assert.True((await Get("/v1/culture/p1")).GetProperty("author").GetProperty("bornApprox").GetBoolean());
        Assert.True((await Get("/v1/culture/authors")).GetProperty("authors")[0].GetProperty("bornApprox").GetBoolean());
    }

    private static JsonArray Figures() => new(
        new JsonObject
        {
            ["nome"] = "[ESEMPIO] Prima", ["riga"] = "[ESEMPIO] riga uno", ["comera"] = "[ESEMPIO] com'era", ["chi"] = "[ESEMPIO] chi minacciava", ["quando"] = "[ESEMPIO] quando",
            ["passo"] = new JsonObject { ["testo"] = "[ESEMPIO] «passo»", ["pagina"] = "89-90", ["immagine"] = Image },
            ["parole"] = new JsonArray(new JsonObject { ["parola"] = "[ESEMPIO] Sùrbile", ["lingua"] = "nuorese" }, new JsonObject { ["parola"] = "[ESEMPIO] Mancante", ["lingua"] = "nuorese" }),
        },
        new JsonObject { ["nome"] = "[ESEMPIO] Seconda", ["riga"] = "[ESEMPIO] riga due" });

    [Fact]
    public async Task A_curiosity_has_figure_cards_where_a_missing_field_is_null_never_invented()
    {
        await Load(Curiosity("c1", Figures()));
        var figures = (await Get("/v1/culture/c1")).GetProperty("figures");
        Assert.Equal(2, figures.GetArrayLength());
        var first = figures[0];
        Assert.Equal("[ESEMPIO] Prima", first.GetProperty("name").GetString());
        Assert.Equal("[ESEMPIO] riga uno", first.GetProperty("summary").GetString());
        Assert.Equal("[ESEMPIO] com'era", first.GetProperty("looks").GetString());
        Assert.Equal("[ESEMPIO] chi minacciava", first.GetProperty("threatens").GetString());
        Assert.Equal("[ESEMPIO] quando", first.GetProperty("whenWhere").GetString());
        Assert.Equal("89-90", first.GetProperty("quote").GetProperty("page").GetString());
        Assert.Equal("[ESEMPIO] «passo»", first.GetProperty("quote").GetProperty("text").GetString());
        Assert.Equal(Image, first.GetProperty("quote").GetProperty("imageUrl").GetString());
        var second = figures[1];
        foreach (var field in new[] { "looks", "threatens", "whenWhere", "quote" }) Assert.Equal(JsonValueKind.Null, second.GetProperty(field).ValueKind);
        Assert.Equal(0, second.GetProperty("words").GetArrayLength());
    }

    [Fact]
    public async Task The_old_figure_format_still_loads_as_cards_with_only_the_short_line()
    {
        await Load(Curiosity("c1", new JsonArray(new JsonArray("[ESEMPIO] Vecchia", "[ESEMPIO] descrizione"))));
        var figure = (await Get("/v1/culture/c1")).GetProperty("figures")[0];
        Assert.Equal("[ESEMPIO] Vecchia", figure.GetProperty("name").GetString());
        Assert.Equal("[ESEMPIO] descrizione", figure.GetProperty("summary").GetString());
        Assert.Equal(JsonValueKind.Null, figure.GetProperty("looks").ValueKind);
        Assert.Equal(1, (await Get("/v1/culture")).GetProperty("curiosities").GetArrayLength());
    }

    [Fact]
    public async Task Figure_words_get_a_unit_id_only_when_the_archive_has_that_word_approved_in_that_language()
    {
        Guid unit;
        await using (var db = _pg.NewDb())
        {
            var archive = Limbas.Api.Endpoints.PublicEndpoints.ArchiveId;
            unit = Guid.NewGuid();
            var spenta = Guid.NewGuid();
            db.Units.AddRange(new Unit { Id = unit, ProjectId = archive, Text = "[esempio] strega", Active = true }, new Unit { Id = spenta, ProjectId = archive, Text = "[esempio] spenta", Active = true });
            db.Proposals.AddRange(
                new Proposal { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = "nuorese", Text = "[ESEMPIO] sùrbile", Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow },
                new Proposal { Id = Guid.NewGuid(), UnitId = spenta, LanguageCode = "nuorese", Text = "[ESEMPIO] mancante", Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await db.Units.Where(u => u.Id == spenta).ExecuteUpdateAsync(u => u.SetProperty(x => x.Active, false));     // dopo le forme: il database accende le unità con la prima approvata
        }
        await Load(Curiosity("c1", Figures()));
        var words = (await Get("/v1/culture/c1")).GetProperty("figures")[0].GetProperty("words").EnumerateArray().ToList();
        Assert.Equal(2, words.Count);
        Assert.Equal("[ESEMPIO] Sùrbile", words[0].GetProperty("word").GetString());
        Assert.Equal("nuorese", words[0].GetProperty("language").GetString());
        Assert.Equal(unit, words[0].GetProperty("unitId").GetGuid());                  // senza maiuscole né accenti
        Assert.Equal(JsonValueKind.Null, words[1].GetProperty("unitId").ValueKind);    // l'unità è spenta
        // Una proposta in attesa non conta.
        await using (var db = _pg.NewDb()) await db.Proposals.ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, ProposalStatus.Pending));
        Assert.Equal(JsonValueKind.Null, (await Get("/v1/culture/c1")).GetProperty("figures")[0].GetProperty("words")[0].GetProperty("unitId").ValueKind);
    }

    [Fact]
    public async Task Changing_a_figure_in_the_file_updates_the_item_and_the_same_file_changes_nothing()
    {
        var path = File("schede.json", Curiosity("c1", Figures()));
        await Load(path);
        Assert.Equal(1, (await Load(path)).Unchanged);
        var changed = Figures();
        ((JsonObject)changed[0]!)["comera"] = "[ESEMPIO] com'era, ora scritto meglio";
        var r = await Load(File("schede.json", Curiosity("c1", changed)));
        Assert.Equal((0, 1, 0), (r.Added, r.Updated, r.Unchanged));
        Assert.Equal("[ESEMPIO] com'era, ora scritto meglio", (await Get("/v1/culture/c1")).GetProperty("figures")[0].GetProperty("looks").GetString());
        using var db = _pg.NewDb();
        Assert.Equal(2, db.CultureFigures.Count());
        Assert.Equal(2, db.CultureFigureWords.Count());
    }

    // ---- la panoramica -------------------------------------------------------------------------

    [Fact]
    public async Task The_overview_keeps_its_old_parts_and_adds_section_counts_and_up_to_two_teasers_each()
    {
        var riddles = Base("i1", "indovinelli", "[ESEMPIO] Indovinelli");
        riddles["voci"] = new JsonArray(new JsonObject { ["domanda"] = "[ESEMPIO] domanda", ["italiano"] = "[ESEMPIO] domanda it", ["risposta"] = "r", ["rispostaItaliano"] = "ri" });
        await Load(riddles, Curiosity("c1", Figures()), Poem("p1"), Poem("p2"), Poem("p3"), Rhyme("f1"), Rhyme("f2", kind: "canto"));
        var o = await Get("/v1/culture");
        Assert.Equal(JsonValueKind.Object, o.GetProperty("featured").ValueKind);
        Assert.Equal(1, o.GetProperty("riddles").GetArrayLength());
        Assert.Equal(1, o.GetProperty("curiosities").GetArrayLength());
        var sections = o.GetProperty("sections");
        Assert.Equal((2, 1, 3, 1), (sections.GetProperty("filastrocche").GetInt32(), sections.GetProperty("indovinelli").GetInt32(), sections.GetProperty("poesie").GetInt32(), sections.GetProperty("curiosita").GetInt32()));
        var teasers = o.GetProperty("teasers");
        Assert.Equal(2, teasers.GetProperty("poesie").GetArrayLength());
        Assert.Equal(new[] { "p3", "p2" }, teasers.GetProperty("poesie").EnumerateArray().Select(t => t.GetProperty("id").GetString()));
        Assert.Equal(2, teasers.GetProperty("filastrocche").GetArrayLength());
        Assert.Equal("[ESEMPIO] domanda", teasers.GetProperty("indovinelli")[0].GetProperty("firstVerse").GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.Null, teasers.GetProperty("curiosita")[0].GetProperty("firstVerse").ValueKind);
        foreach (var section in new[] { "filastrocche", "indovinelli", "poesie", "curiosita" })
            Assert.Equal((await Items($"section={section}")).GetProperty("total").GetInt32(), sections.GetProperty(section).GetInt32());
    }

    [Fact]
    public async Task An_empty_database_has_zero_counts_and_empty_teasers_and_empty_pages()
    {
        var o = await Get("/v1/culture");
        Assert.Equal(0, o.GetProperty("sections").GetProperty("poesie").GetInt32());
        foreach (var section in new[] { "filastrocche", "indovinelli", "poesie", "curiosita" }) Assert.Equal(0, o.GetProperty("teasers").GetProperty(section).GetArrayLength());
        var page = await Items("section=poesie");
        Assert.Equal(0, page.GetProperty("total").GetInt32());
        Assert.Equal(0, page.GetProperty("facets").GetProperty("languages").GetArrayLength());
        Assert.Equal(0, (await Get("/v1/culture/authors")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task The_new_routes_use_the_public_cache_header_and_the_same_rate_limit_policy()
    {
        await Load(Poem("p1"));
        var id = await AuthorId("[ESEMPIO] Giuanne Esempiu");
        foreach (var url in new[] { "/v1/culture/items?section=poesie", "/v1/culture/authors", $"/v1/culture/authors/{id}" })
            Assert.Equal("public, max-age=60", (await Client().GetAsync(url)).Headers.CacheControl?.ToString());
        // Il limite: con un tetto di 3 richieste al minuto la quarta è 429, come per le altre rotte pubbliche.
        using var limited = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = "http://limbas.localhost", ["RateLimits:PublicPerMinute"] = "3", ["Public:CacheSeconds"] = "0",
        })));
        var client = limited.CreateClient();
        var codes = new List<HttpStatusCode>();
        for (var n = 0; n < 5; n++) codes.Add((await client.GetAsync("/v1/culture/items?section=poesie")).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, codes);
    }

    [Fact]
    public async Task The_number_of_queries_does_not_grow_with_the_number_of_elements()
    {
        async Task<int[]> Measure()
        {
            var counts = new List<int>();
            foreach (var url in new[] { "/v1/culture/items?section=poesie&limit=50", "/v1/culture/authors?limit=50", "/v1/culture" })
            {
                await Client().GetAsync(url);                       // scalda
                _counter.Reset();
                Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync(url)).StatusCode);
                counts.Add(_counter.Count);
            }
            return [.. counts];
        }
        await Load(Enumerable.Range(1, 3).Select(n => Poem($"a{n}", author: Author($"[ESEMPIO] Autore {n}", "Orune", 1900 + n), topics: ["natura"])).ToArray());
        var few = await Measure();
        await Load(Enumerable.Range(1, 40).Select(n => Poem($"b{n}", author: Author($"[ESEMPIO] Persona {n}", "Bitti", 1800 + n), topics: ["amore", "natura"], language: n % 2 == 0 ? "sdc" : "nuorese")).ToArray());
        var many = await Measure();
        Assert.Equal(few, many);
        Assert.All(many, n => Assert.InRange(n, 1, 12));
        // Il dettaglio di un autore con molte poesie e la scheda di una curiosità con molte parole: nemmeno loro una query per riga.
        var author = await AuthorId("[ESEMPIO] Autore 1");
        await Load(File(Enumerable.Range(1, 30).Select(n => Poem($"c{n}", author: Author("[ESEMPIO] Prolifico", "Orune", 1950, died: null))).ToArray()));
        var prolific = await AuthorId("[ESEMPIO] Prolifico");
        await Client().GetAsync($"/v1/culture/authors/{prolific}");
        _counter.Reset();
        await Client().GetAsync($"/v1/culture/authors/{prolific}");
        var many30 = _counter.Count;
        await Client().GetAsync($"/v1/culture/authors/{author}");
        _counter.Reset();
        await Client().GetAsync($"/v1/culture/authors/{author}");
        Assert.Equal(_counter.Count, many30);
    }

    [Fact]
    public async Task Rhymes_songs_and_lullabies_can_have_topics_and_a_curiosity_keeps_working_without_figures()
    {
        await Load(Rhyme("f1", topics: ["natura"]), Rhyme("f2", kind: "canto", topics: ["natura", "amore"]), Curiosity("c1", null));
        Assert.Equal(new[] { "f2", "f1" }, Ids(await Items("section=filastrocche&topic=natura")));
        Assert.Equal(new[] { "c1" }, Ids(await Items("section=curiosita")));
        Assert.Equal(0, (await Get("/v1/culture/c1")).GetProperty("figures").GetArrayLength());
    }
}
