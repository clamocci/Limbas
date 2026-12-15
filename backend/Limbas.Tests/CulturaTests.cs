// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Application;
using Limbas.Api.Endpoints;
using Limbas.Domain;
using Limbas.Infrastructure.Macondo;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Un database tutto suo: i test svuotano le tabelle di «Cultura» a ogni prova.</summary>
[CollectionDefinition("pg-cultura")]
public class PgCulturaCollection : ICollectionFixture<PostgresFixture>;

/// <summary>Le regole del calendario, senza database.</summary>
public class CulturePeriodTests
{
    private static DateOnly Rome(string utc) => CulturePeriod.Today(DateTimeOffset.Parse(utc));

    [Theory]
    [InlineData("2026-12-20T10:00:00Z", true)]      // dentro, prima dell'anno nuovo
    [InlineData("2026-12-31T10:00:00Z", true)]
    [InlineData("2027-01-03T10:00:00Z", true)]      // dentro, dopo l'anno nuovo: il periodo cavalca l'anno
    [InlineData("2027-01-06T10:00:00Z", true)]      // l'ultimo giorno è incluso
    [InlineData("2027-01-07T10:00:00Z", false)]
    [InlineData("2026-06-15T10:00:00Z", false)]
    [InlineData("2026-12-14T10:00:00Z", false)]
    [InlineData("2026-12-15T10:00:00Z", true)]      // il primo giorno è incluso
    public void A_period_across_the_new_year(string utc, bool inside) => Assert.Equal(inside, CulturePeriod.Contains("12-15", "01-06", Rome(utc)));

    [Fact]
    public void The_day_is_the_one_in_Rome_not_in_UTC()
    {
        // 23:30 UTC del 6 gennaio sono già le 00:30 del 7 a Roma: il periodo è finito.
        Assert.Equal(new DateOnly(2027, 1, 7), Rome("2027-01-06T23:30:00Z"));
        Assert.False(CulturePeriod.Contains("12-15", "01-06", Rome("2027-01-06T23:30:00Z")));
        // 23:30 UTC del 14 dicembre sono già le 00:30 del 15: il periodo comincia.
        Assert.True(CulturePeriod.Contains("12-15", "01-06", Rome("2026-12-14T23:30:00Z")));
        // Estate: UTC+2.
        Assert.Equal(new DateOnly(2026, 7, 2), Rome("2026-07-01T22:30:00Z"));
    }

    [Fact]
    public void A_period_inside_one_year_and_the_leap_day()
    {
        Assert.True(CulturePeriod.Contains("03-01", "03-31", new DateOnly(2026, 3, 15)));
        Assert.False(CulturePeriod.Contains("03-01", "03-31", new DateOnly(2026, 4, 1)));
        Assert.True(CulturePeriod.Contains("02-29", "03-02", new DateOnly(2027, 3, 1)));
        Assert.Null(CulturePeriod.Parse("02-30"));
        Assert.Null(CulturePeriod.Parse("13-01"));
        Assert.Null(CulturePeriod.Parse("1-1"));
        Assert.NotNull(CulturePeriod.Parse("02-29"));
        Assert.False(CulturePeriod.Contains(null, null, new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void Featured_prefers_the_period_that_started_last_then_the_last_loaded()
    {
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var items = new[]
        {
            (Id: "natale", From: "12-01", To: "01-06", At: t0),
            (Id: "candelarju", From: "12-15", To: "01-06", At: t0.AddMinutes(1)),
            (Id: "estate", From: "06-01", To: "08-31", At: t0.AddMinutes(2)),
        };
        var (item, inPeriod) = CulturePeriod.Featured(items, i => i.From, i => i.To, i => i.At, new DateOnly(2026, 12, 20));
        Assert.True(inPeriod);
        Assert.Equal("candelarju", item.Id);
        (item, inPeriod) = CulturePeriod.Featured(items, i => i.From, i => i.To, i => i.At, new DateOnly(2026, 4, 10));
        Assert.False(inPeriod);
        Assert.Equal("estate", item.Id);
    }
}

[Collection("pg-cultura")]
public class CulturaTests : IDisposable
{
    private readonly PostgresFixture _pg;
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero));
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _dir;

    public CulturaTests(PostgresFixture pg)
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
            b.ConfigureServices(s => s.AddSingleton<TimeProvider>(_clock));
        });
        _dir = Path.Combine(Path.GetTempPath(), "cultura-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { _factory.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }

    // ---- aiuti ----------------------------------------------------------------------------

    private const string Image = "https://esempio.invalid/pagina-1";

    /// <summary>Un elemento di prova, segnato [ESEMPIO]: nessun testo vero dei file del repository.</summary>
    private static string Rhyme(string id, string? period = null, bool verified = true, string source = "", string title = "[ESEMPIO] Filastrocca", string lines = "")
    {
        var versi = lines.Length > 0 ? lines : """[["[ESEMPIO] primo verso","[ESEMPIO] prima riga"],["[ESEMPIO] secondo verso","[ESEMPIO] seconda riga"],["[ESEMPIO] terzo verso","[ESEMPIO] terza riga"],["[ESEMPIO] quarto verso","[ESEMPIO] quarta riga"]]""";
        return $$"""
            {"id":"{{id}}","tipo":"filastrocca","titolo":"{{title}}","lingua":"nuorese","paese":"Nuoro",
             {{(period is null ? "" : $$"""
            "periodo":{"dal":"{{period[..5]}}","al":"{{period[6..]}}"},
            """)}}
             "quando":"31 dicembre","anteprima":"[ESEMPIO] anteprima","versi":{{versi}},
             {{source}} "verificato":{{(verified ? "true" : "false")}}}
            """;
    }

    private static string Source(int page = 1) => $$""" "fonte":{"pagina":{{page}},"immagine":"{{Image}}"}, """;

    private string File(string name, params string[] elements)
    {
        var path = Path.Combine(_dir, name);
        System.IO.File.WriteAllText(path, $$"""
            {"fonte":{"autore":"[ESEMPIO] Autore","opera":"[ESEMPIO] Opera","anno":1894,"licenza":"pubblico dominio","copia":"https://esempio.invalid/copia"},
             "elementi":[{{string.Join(",", elements)}}]}
            """);
        return path;
    }

    private async Task<CultureLoader.Result> Load(string path)
    {
        await using var db = _pg.NewDb();
        return await new CultureLoader(db, TimeProvider.System).LoadAsync(path);
    }

    private HttpClient Client() => _factory.CreateClient();
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private async Task<JsonElement> Overview(string utc)
    {
        _clock.Now = DateTimeOffset.Parse(utc);
        var r = await Client().GetAsync("/v1/culture");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await J(r);
    }
    private int Count(Func<IQueryable<CultureItem>, IQueryable<CultureItem>> q) { using var db = _pg.NewDb(); return q(db.CultureItems.AsNoTracking()).Count(); }

    // ---- il caricamento ---------------------------------------------------------------------

    [Fact]
    public async Task Only_verified_elements_with_a_source_enter_the_others_are_ignored_and_counted()
    {
        var path = File("a.json",
            Rhyme("buona", source: Source()),
            Rhyme("non-verificata", verified: false, source: Source()),
            Rhyme("senza-pagina", source: """ "fonte":{"immagine":"https://esempio.invalid/p"}, """),
            Rhyme("senza-immagine", source: """ "fonte":{"pagina":3}, """),
            Rhyme("licenza-strana", source: """ "fonte":{"pagina":3,"immagine":"https://esempio.invalid/p","licenza":"tutti i diritti"}, """),
            Rhyme("indirizzo-pericoloso", source: """ "fonte":{"pagina":3,"immagine":"javascript:alert(1)"}, """));
        var r = await Load(path);
        Assert.Equal(1, r.Added);
        Assert.Equal(5, r.Ignored.Count);
        Assert.Equal(new[] { CultureLoader.NotVerified }, r.Ignored.Where(i => i.Id == "non-verificata").Select(i => i.Reason));
        Assert.All(r.Ignored.Where(i => i.Id != "non-verificata"), i => Assert.Equal(CultureLoader.NoSource, i.Reason));
        Assert.Equal(1, Count(q => q));
        Assert.Equal(1, Count(q => q.Where(i => i.Id == "buona")));
    }

    [Fact]
    public async Task A_file_without_the_verified_flag_or_with_it_set_to_a_string_loads_nothing()
    {
        var path = File("b.json", Rhyme("senza-bandiera", source: Source()).Replace("\"verificato\":true", "\"verificato\":\"true\""),
            Rhyme("nulla", source: Source()).Replace("\"verificato\":true", "\"verificato\":null"));
        var r = await Load(path);
        Assert.Equal(0, r.Added);
        Assert.Equal(2, r.Ignored.Count);
        Assert.Equal(0, Count(q => q));
    }

    [Fact]
    public async Task Reloading_twice_changes_nothing()
    {
        var path = File("c.json", Rhyme("uno", period: "12-15:01-06", source: Source()), Rhyme("due", source: Source(2)));
        var first = await Load(path);
        Assert.Equal(2, first.Added);
        List<(string Id, DateTimeOffset Up, DateTimeOffset Loaded)> Snapshot() { using var db = _pg.NewDb(); return db.CultureItems.AsNoTracking().OrderBy(i => i.Id).AsEnumerable().Select(i => (i.Id, i.UpdatedAt, i.LoadedAt)).ToList(); }
        var before = Snapshot();
        var second = await Load(path);
        Assert.Equal((0, 0, 2, 0), (second.Added, second.Updated, second.Unchanged, second.SwitchedOff));
        Assert.Equal(before, Snapshot());
        using var db = _pg.NewDb();
        Assert.Equal(8, db.CultureLines.Count());
    }

    [Fact]
    public async Task An_element_removed_from_the_file_is_switched_off_not_deleted_and_comes_back_with_the_file()
    {
        var one = Rhyme("resta", source: Source());
        var two = Rhyme("va-via", source: Source(2));
        var path = File("d.json", one, two);
        await Load(path);
        File("d.json", one);
        var r = await Load(path);
        Assert.Equal(1, r.SwitchedOff);
        Assert.Equal(2, Count(q => q));                                           // la riga c'è ancora
        Assert.Equal(1, Count(q => q.Where(i => i.Active)));
        using (var db = _pg.NewDb()) Assert.Equal(4, db.CultureLines.Count(l => l.ItemId == "va-via"));   // anche le sue righe
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/va-via")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync("/v1/culture/resta")).StatusCode);

        File("d.json", one, two);
        r = await Load(path);
        Assert.Equal((0, 1, 1, 0), (r.Added, r.Updated, r.Unchanged, r.SwitchedOff));
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync("/v1/culture/va-via")).StatusCode);
    }

    [Fact]
    public async Task An_element_that_is_no_longer_verified_is_switched_off()
    {
        var path = File("e.json", Rhyme("ritirata", source: Source()));
        await Load(path);
        File("e.json", Rhyme("ritirata", verified: false, source: Source()));
        var r = await Load(path);
        Assert.Equal(1, r.SwitchedOff);
        Assert.Single(r.Ignored);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/ritirata")).StatusCode);
    }

    [Fact]
    public async Task An_element_dropped_from_one_file_does_not_touch_another_file()
    {
        var a = File("f1.json", Rhyme("del-primo", source: Source()));
        var b = File("f2.json", Rhyme("del-secondo", source: Source()));
        await Load(a);
        await Load(b);
        File("f1.json", Rhyme("altro-del-primo", source: Source()));
        var r = await Load(a);
        Assert.Equal(1, r.SwitchedOff);
        Assert.Equal(HttpStatusCode.OK, (await Client().GetAsync("/v1/culture/del-secondo")).StatusCode);
    }

    [Fact]
    public async Task A_wrong_shape_stops_everything_and_writes_nothing()
    {
        var path = File("g.json", Rhyme("buona", source: Source()), Rhyme("lingua-che-non-c-e", source: Source()).Replace("\"nuorese\"", "\"klingon\""));
        var e = await Assert.ThrowsAsync<SourceException>(() => Load(path));
        Assert.Equal("invalid_payload", e.Code);
        Assert.Equal(0, Count(q => q));
        File("g.json", Rhyme("senza-versi", source: Source(), lines: "[]"));
        await Assert.ThrowsAsync<SourceException>(() => Load(path));
        File("g.json", Rhyme("periodo", period: "13-40:01-06", source: Source()));
        await Assert.ThrowsAsync<SourceException>(() => Load(path));
        File("g.json", Rhyme("doppia", source: Source()), Rhyme("doppia", source: Source()));
        await Assert.ThrowsAsync<SourceException>(() => Load(path));
        File("g.json", Rhyme("Maiuscole Non Vanno", source: Source()));
        await Assert.ThrowsAsync<SourceException>(() => Load(path));
        Assert.Equal(0, Count(q => q));
    }

    [Fact]
    public async Task The_texts_are_kept_exactly_as_written()
    {
        var versi = """[["Chi est naschidu su Sennòre.  jà l'isco","è nato  il Signore."],["  chi nor duret un annu,","che ci duri un anno, "]]""";
        await Load(File("h.json", Rhyme("testi", source: Source(), lines: versi, title: "Su  candelarju")));
        using var db = _pg.NewDb();
        var lines = db.CultureLines.AsNoTracking().Where(l => l.ItemId == "testi").OrderBy(l => l.Position).ToList();
        Assert.Equal("Chi est naschidu su Sennòre.  jà l'isco", lines[0].Text);
        Assert.Equal("  chi nor duret un annu,", lines[1].Text);
        Assert.Equal("che ci duri un anno, ", lines[1].Translation);
        Assert.Equal("Su  candelarju", db.CultureItems.Single(i => i.Id == "testi").Title);
    }

    [Fact]
    public async Task A_curiosity_without_text_is_ignored_and_one_with_text_is_listed()
    {
        string Curiosity(string id, string extra) => $$"""{"id":"{{id}}","tipo":"curiosita","titolo":"[ESEMPIO] {{id}}","lingua":"nuorese","anteprima":"[ESEMPIO] anteprima",{{extra}} {{Source()}} "verificato":true}""";
        var r = await Load(File("i.json", Curiosity("vuota", ""), Curiosity("scritta", "\"introduzione\":\"[ESEMPIO] testo\",")));
        Assert.Equal(1, r.Added);
        Assert.Equal(CultureLoader.NoText, Assert.Single(r.Ignored).Reason);
        var list = (await Overview("2026-12-20T10:00:00Z")).GetProperty("curiosities");
        Assert.Equal(new[] { "scritta" }, list.EnumerateArray().Select(c => c.GetProperty("id").GetString()));
    }

    // ---- il server ---------------------------------------------------------------------------

    [Theory]
    [InlineData("2026-12-20T10:00:00Z", "natalizia", true)]
    [InlineData("2026-12-31T10:00:00Z", "natalizia", true)]
    [InlineData("2027-01-03T10:00:00Z", "natalizia", true)]
    [InlineData("2027-01-07T10:00:00Z", "ultima", false)]
    [InlineData("2026-06-15T10:00:00Z", "ultima", false)]
    [InlineData("2027-01-06T23:30:00Z", "ultima", false)]       // a Roma è già il 7
    [InlineData("2026-12-31T23:30:00Z", "natalizia", true)]     // a Roma è l'1 gennaio
    public async Task Featured_follows_the_calendar_with_the_Rome_day_even_across_the_new_year(string utc, string expected, bool inPeriod)
    {
        await Load(File("j.json", Rhyme("natalizia", period: "12-15:01-06", source: Source()), Rhyme("ultima", source: Source())));
        var featured = (await Overview(utc)).GetProperty("featured");
        Assert.Equal(expected, featured.GetProperty("id").GetString());
        Assert.Equal(inPeriod, featured.GetProperty("inPeriod").GetBoolean());
        Assert.Equal(3, featured.GetProperty("verses").GetArrayLength());       // solo l'inizio, per la fascia
    }

    [Fact]
    public async Task Out_of_the_period_the_last_loaded_rhyme_song_or_lullaby_is_featured_never_a_riddle_or_a_curiosity()
    {
        string Other(string id, string kind) => Rhyme(id, source: Source()).Replace("\"filastrocca\"", $"\"{kind}\"");
        string Riddles(string id) => $$"""{"id":"{{id}}","tipo":"indovinelli","titolo":"[ESEMPIO] Indovinelli","lingua":"nuorese","voci":[{"domanda":"[ESEMPIO] d","italiano":"[ESEMPIO] i","risposta":"[ESEMPIO] r","rispostaItaliano":"[ESEMPIO] ri"}], {{Source()}} "verificato":true}""";
        await Load(File("k.json", Other("a-canto", "canto"), Other("b-ninna", "ninna-nanna"), Riddles("d-indovinelli")));
        Assert.Equal("b-ninna", (await Overview("2026-06-15T10:00:00Z")).GetProperty("featured").GetProperty("id").GetString());
    }

    [Fact]
    public async Task Without_any_element_the_overview_is_empty_and_nothing_breaks()
    {
        var o = await Overview("2026-12-20T10:00:00Z");
        Assert.Equal(JsonValueKind.Null, o.GetProperty("featured").ValueKind);
        Assert.Equal(0, o.GetProperty("riddles").GetArrayLength());
        Assert.Equal(0, o.GetProperty("curiosities").GetArrayLength());
    }

    [Fact]
    public async Task The_overview_carries_riddles_in_pairs_with_the_source_and_the_detail_everything_else()
    {
        string Riddles() => $$"""{"id":"indov","tipo":"indovinelli","titolo":"[ESEMPIO] Indovinelli","lingua":"nuorese","paese":"Nuoro","voci":[{"domanda":"[ESEMPIO] d1","italiano":"[ESEMPIO] i1","risposta":"[ESEMPIO] r1","rispostaItaliano":"[ESEMPIO] ri1"},{"domanda":"[ESEMPIO] d2","italiano":"[ESEMPIO] i2","risposta":"[ESEMPIO] r2","rispostaItaliano":"[ESEMPIO] ri2"}], {{Source(64)}} "verificato":true}""";
        await Load(File("l.json", Riddles(), Rhyme("filastrocca", source: Source(90) + "\"nota\":\"[ESEMPIO] nota\",\"introduzione\":\"[ESEMPIO] intro\",\"seNonAprono\":[[\"[ESEMPIO] alt\",\"[ESEMPIO] alt it\"]],\"paroleDaRicordare\":[[\"[ESEMPIO] parola\",\"[ESEMPIO] significato\"]],")));
        var o = await Overview("2026-12-20T10:00:00Z");
        var set = Assert.Single(o.GetProperty("riddles").EnumerateArray());
        Assert.Equal("Sardo nuorese", set.GetProperty("language").GetProperty("name").GetString());
        Assert.Equal(2, set.GetProperty("riddles").GetArrayLength());
        Assert.Equal("[ESEMPIO] r2", set.GetProperty("riddles")[1].GetProperty("answer").GetString());
        Assert.Equal("64", set.GetProperty("source").GetProperty("page").GetString());
        Assert.Equal(Image, set.GetProperty("source").GetProperty("pageImage").GetString());

        var d = await J(await Client().GetAsync("/v1/culture/filastrocca"));
        Assert.Equal("[ESEMPIO] intro", d.GetProperty("intro").GetString());
        Assert.Equal(4, d.GetProperty("verses").GetArrayLength());
        Assert.Equal("[ESEMPIO] primo verso", d.GetProperty("verses")[0].GetProperty("text").GetString());
        Assert.Equal("[ESEMPIO] prima riga", d.GetProperty("verses")[0].GetProperty("translation").GetString());
        Assert.Equal("[ESEMPIO] alt", d.GetProperty("alternative")[0].GetProperty("text").GetString());
        Assert.Equal("[ESEMPIO] significato", d.GetProperty("words")[0].GetProperty("translation").GetString());
        Assert.Equal("pubblico dominio", d.GetProperty("source").GetProperty("license").GetString());
        Assert.Equal("90", d.GetProperty("source").GetProperty("page").GetString());
        Assert.Equal("https://esempio.invalid/copia", d.GetProperty("source").GetProperty("copy").GetString());
        Assert.Equal("Sardo nuorese", d.GetProperty("language").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Public_reads_use_the_public_cache_header_and_an_unknown_id_is_a_404()
    {
        await Load(File("m.json", Rhyme("una", source: Source())));
        var r = await Client().GetAsync("/v1/culture/una");
        Assert.Equal("public, max-age=60", r.Headers.CacheControl?.ToString());
        Assert.Equal("public, max-age=60", (await Client().GetAsync("/v1/culture")).Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/non-c-e")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/Una")).StatusCode);
    }

    [Fact]
    public async Task An_unverified_or_switched_off_element_never_leaves_any_public_route()
    {
        await Load(File("n.json", Rhyme("visibile", source: Source()), Rhyme("nascosta", verified: false, source: Source())));
        var o = await Overview("2026-12-20T10:00:00Z");
        Assert.Equal("visibile", o.GetProperty("featured").GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/nascosta")).StatusCode);
        using (var db = _pg.NewDb()) await db.CultureItems.Where(i => i.Id == "visibile").ExecuteUpdateAsync(u => u.SetProperty(i => i.Active, false));
        Assert.Equal(JsonValueKind.Null, (await Overview("2026-12-20T10:00:00Z")).GetProperty("featured").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await Client().GetAsync("/v1/culture/visibile")).StatusCode);
    }

    [Fact]
    public async Task The_search_routes_do_not_know_about_culture()
    {
        await Load(File("o.json", Rhyme("cercami", source: Source(), title: "[ESEMPIO] Cercamiqui")));
        var search = await J(await Client().GetAsync("/v1/search?q=Cercamiqui"));
        Assert.DoesNotContain("Cercamiqui", search.GetRawText());
        var phrases = await Client().GetStringAsync("/v1/phrases");
        Assert.DoesNotContain("Cercamiqui", phrases);
    }

    [Fact]
    public async Task The_real_files_of_the_repository_load_completely_and_the_featured_one_is_the_candle_rhyme_at_year_end()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "data", "cultura"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var r = await Load(Path.Combine(dir!, "data", "cultura"));
        Assert.Empty(r.Ignored);
        Assert.True(r.Added >= 3);
        Assert.Equal("su-candelarju", (await Overview("2026-12-31T10:00:00Z")).GetProperty("featured").GetProperty("id").GetString());
        var d = await J(await Client().GetAsync("/v1/culture/su-candelarju"));
        Assert.Equal("chi nor duret un annu,", d.GetProperty("verses")[2].GetProperty("text").GetString());      // la grafia del 1894, com'è
        Assert.Equal(12, d.GetProperty("verses").GetArrayLength());
        Assert.Equal(3, (await Overview("2026-12-31T10:00:00Z")).GetProperty("riddles")[0].GetProperty("riddles").GetArrayLength());
    }

    [Fact]
    public async Task The_wikisource_poems_load_without_ignored_pieces_and_keep_the_text_and_the_source()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "data", "cultura"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var r = await Load(Path.Combine(dir!, "data", "cultura", "wikisource-sardu-pubblico-dominio.json"));
        Assert.Empty(r.Ignored);
        Assert.Equal(6, r.Added);
        var d = await J(await Client().GetAsync("/v1/culture/tancas-serradas-murenu"));
        Assert.Equal("Tancas serradas a muru", d.GetProperty("verses")[0].GetProperty("text").GetString());
        Assert.Equal(4, d.GetProperty("verses").GetArrayLength());
        await using var db = _pg.NewDb();
        var item = await db.CultureItems.AsNoTracking().SingleAsync(i => i.Id == "tancas-serradas-murenu");
        Assert.Equal("https://wikisource.org/wiki/Tancas_serradas_a_muru", item.SourceImageUrl);
        Assert.Equal(CultureKinds.PublicDomain, item.License);
        Assert.Equal("«Tancas serradas a muru»", CultureQueries.PageLabel(item.SourcePage));
        Assert.Equal("p. 90", CultureQueries.PageLabel("90"));
        // niente resti del wiki nei versi sardi
        var lines = await db.CultureLines.AsNoTracking().Where(l => l.ItemId.EndsWith("-mereu") || l.ItemId.EndsWith("-mannu") || l.ItemId.EndsWith("-angius") || l.ItemId.EndsWith("-licheri") || l.ItemId.EndsWith("-murenu")).ToListAsync();
        Assert.NotEmpty(lines);
        Assert.All(lines, l => { foreach (var bad in new[] { "\'\'", "[[", "{{", "<" }) Assert.DoesNotContain(bad, l.Text); });
    }
}
