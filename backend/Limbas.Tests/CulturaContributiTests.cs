// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>
/// S2: le persone inseriscono, il curatore della lingua approva. Tutti i dati sono [ESEMPIO] (nomi e paesi inventati, mai persone vere).
/// L'orologio è fisso all'11/12/2026: 1956 è «esattamente 70 anni fa», 1955 «71».
/// </summary>
[Collection("pg-cultura")]
public class CulturaContributiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private const string Secret = "Segreto";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly FixedClock _clock = new(DateTimeOffset.Parse("2026-12-11T10:00:00Z"));
    private readonly WebApplicationFactory<Program> _factory;

    public CulturaContributiTests(PostgresFixture pg) : this(pg, "0") { }

    internal CulturaContributiTests(PostgresFixture pg, string cacheSeconds)
    {
        _pg = pg;
        using (var db = pg.NewDb()) db.Database.ExecuteSqlRaw("TRUNCATE limbas.culture_lines, limbas.culture_items, limbas.culture_authors CASCADE");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:PublicPerMinute"] = "100000",
                ["RateLimits:AuthPerHour"] = "1000", ["Public:CacheSeconds"] = cacheSeconds,
            }));
            b.ConfigureServices(s => { s.AddSingleton<TimeProvider>(_clock); s.AddSingleton<Limbas.Application.IEmailSender>(_mail); });
        });
    }

    public void Dispose() => _factory.Dispose();

    // ---- aiuti -----------------------------------------------------------------------------

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag, bool curator = false, bool showName = true, string language = "nuorese")
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        if (curator) { db.Curators.Add(new Curator { UserId = id, LanguageCode = language }); await db.SaveChangesAsync(); }
        return (c, id);
    }

    private static JsonObject NewAuthor(string name = "Zzautore Segreto", string place = "Luogosegreto", int born = 1921, int? died = 1998, string? bio = "[ESEMPIO] Faceva il pastore.")
    {
        var a = new JsonObject { ["name"] = name, ["place"] = place, ["born"] = born };
        if (died is not null) a["died"] = died;
        if (bio is not null) { a["bio"] = bio; a["bioBy"] = "[ESEMPIO] Anna, sua nipote"; }
        return a;
    }

    private static JsonObject Poem(JsonObject? author = null, string relation = "erede", string title = "[ESEMPIO] Titolo Segreto", string language = "nuorese", string place = "Luogosegreto")
    {
        var o = Base("poesia", title, language, place);
        o["topics"] = new JsonArray("natura");
        o["verses"] = new JsonArray(Verse("[ESEMPIO] primo verso segreto", "[ESEMPIO] prima riga"), Verse("[ESEMPIO] secondo verso", "[ESEMPIO] seconda riga"));
        o["newAuthor"] = author ?? NewAuthor();
        o["relation"] = relation;
        o["relationWord"] = "nipote";
        return o;
    }

    private static JsonObject Rhyme(string kind = "filastrocca", string title = "[ESEMPIO] Filastrocca Segreta")
    {
        var o = Base(kind, title, "nuorese", "Luogosegreto");
        o["topics"] = new JsonArray("casa-famiglia");
        o["verses"] = new JsonArray(Verse("[ESEMPIO] verso uno", "[ESEMPIO] riga uno"));
        return o;
    }

    private static JsonObject Riddles(string title = "[ESEMPIO] Indovinelli Segreti")
    {
        var o = Base("indovinelli", title, "nuorese", null);
        o["riddles"] = new JsonArray(new JsonObject { ["question"] = "[ESEMPIO] domanda", ["translation"] = "[ESEMPIO] domanda it", ["answer"] = "[ESEMPIO] risposta", ["answerTranslation"] = "[ESEMPIO] risposta it" });
        return o;
    }

    private static JsonObject Base(string kind, string title, string language, string? place) => new()
    {
        ["kind"] = kind, ["title"] = title, ["language"] = language, ["place"] = place, ["origin"] = new JsonObject { ["kind"] = "quaderno" }, ["consent"] = true,
    };

    private static JsonObject Verse(string text, string translation) => new() { ["text"] = text, ["translation"] = translation };

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<HttpResponseMessage> Post(HttpClient c, JsonObject body) => await c.PostAsJsonAsync("/v1/culture/contributions", body);

    private static async Task<string> Submit(HttpClient c, JsonObject body)
    {
        var r = await Post(c, body);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    private static async Task<string> Error(HttpResponseMessage r, HttpStatusCode status)
    {
        Assert.Equal(status, r.StatusCode);
        return (await Json(r)).GetProperty("error").GetString()!;
    }

    private async Task<Guid> AuthorOf(string itemId) { await using var db = _pg.NewDb(); return (await db.CultureItems.SingleAsync(i => i.Id == itemId)).AuthorId!.Value; }

    private static async Task Approve(HttpClient curator, string id, object? corrections = null) =>
        Assert.Equal(HttpStatusCode.NoContent, (await curator.ApproveCulture(id, corrections ?? new { })).StatusCode);

    /// <summary>Niente di ciò che è «segreto» (id, titolo, autore, paese) in nessuna rotta pubblica, né le rotte dell'elemento e dell'autore.</summary>
    private async Task AssertInvisible(string id, Guid? authorId, params string[] queries)
    {
        var anon = NewClient();
        var urls = new List<string>
        {
            "/v1/culture", "/v1/culture/items?section=poesie", "/v1/culture/items?section=filastrocche", "/v1/culture/items?section=indovinelli",
            "/v1/culture/items?section=poesie&q=segreto", "/v1/culture/items?section=poesie&topic=natura", "/v1/culture/items?section=poesie&place=Luogosegreto",
            "/v1/culture/items?section=filastrocche&q=segreta", "/v1/culture/authors", "/v1/culture/authors?q=zzautore", "/v1/culture/authors?place=Luogosegreto",
        };
        if (authorId is { } a) { urls.Add($"/v1/culture/items?section=poesie&author={a}"); urls.Add($"/v1/culture/authors/{a}"); }
        urls.AddRange(queries);
        foreach (var url in urls)
        {
            var response = await anon.GetAsync(url);
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(Secret, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(id, text);
            Assert.DoesNotContain("Luogosegreto", text);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/v1/culture/{id}")).StatusCode);
        if (authorId is { } b) Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/v1/culture/authors/{b}")).StatusCode);
        var overview = await Json(await anon.GetAsync("/v1/culture"));
        foreach (var section in new[] { "filastrocche", "indovinelli", "poesie", "curiosita" }) Assert.Equal(0, overview.GetProperty("sections").GetProperty(section).GetInt32());
    }

    /// <summary>Per la collezione con la cache accesa (<see cref="CulturaContributiCacheTests"/>).</summary>
    internal async Task PanoramicaInCache()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var anon = NewClient();
        Assert.Equal(0, (await Json(await anon.GetAsync("/v1/culture"))).GetProperty("sections").GetProperty("filastrocche").GetInt32());
        var id = await Submit(anna, Rhyme());
        Assert.Equal(0, (await Json(await anon.GetAsync("/v1/culture"))).GetProperty("sections").GetProperty("filastrocche").GetInt32());
        await Approve(curatore, id);
        Assert.Equal(1, (await Json(await anon.GetAsync("/v1/culture"))).GetProperty("sections").GetProperty("filastrocche").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/remove", new { reason = "[ESEMPIO] no" })).StatusCode);
        Assert.Equal(0, (await Json(await anon.GetAsync("/v1/culture"))).GetProperty("sections").GetProperty("filastrocche").GetInt32());
    }

    // ---- inserimento -----------------------------------------------------------------------

    [Fact]
    public async Task Un_contributo_in_attesa_non_esce_da_nessuna_rotta_pubblica_ne_dal_suggerimento()
    {
        var (anna, _) = await SignIn("anna");
        var (bruno, _) = await SignIn("bruno");
        var poem = await Submit(anna, Poem());
        var rhyme = await Submit(anna, Rhyme());
        var riddles = await Submit(anna, Riddles());
        var author = await AuthorOf(poem);
        await AssertInvisible(poem, author);
        await AssertInvisible(rhyme, null);
        await AssertInvisible(riddles, null);

        // Nemmeno come omonimo o suggerimento: l'autore non ha ancora una poesia approvata.
        var suggest = await Json(await bruno.GetAsync("/v1/culture/authors/suggest?name=Zzautore%20Segreto&place=Luogosegreto"));
        Assert.Equal(0, suggest.GetProperty("authors").GetArrayLength());
        // Lei sì, la vede in «I miei contributi», con lo stato.
        var mine = (await Json(await anna.GetAsync("/v1/me/culture"))).GetProperty("items");
        Assert.Equal(3, mine.GetArrayLength());
        Assert.All(mine.EnumerateArray(), i => Assert.Equal("pending", i.GetProperty("status").GetString()));
        Assert.Equal(0, (await Json(await bruno.GetAsync("/v1/me/culture"))).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Un_elemento_approvato_esce_ovunque_con_insertedBy_origine_e_diritti()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var poem = await Submit(anna, Poem());
        await Approve(curatore, poem);

        var anon = NewClient();
        var list = await Json(await anon.GetAsync("/v1/culture/items?section=poesie"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        var summary = list.GetProperty("items")[0];
        Assert.Equal(poem, summary.GetProperty("id").GetString());
        Assert.Equal("erede, nipote", summary.GetProperty("insertedBy").GetProperty("relation").GetString());
        Assert.StartsWith("anna-", summary.GetProperty("insertedBy").GetProperty("name").GetString());
        Assert.Equal("Contributo, 2026", summary.GetProperty("source").GetProperty("label").GetString());
        Assert.Equal("Zzautore Segreto", summary.GetProperty("author").GetProperty("name").GetString());
        // Mai email né id utente in nessuna risposta pubblica.
        var raw = await (await anon.GetAsync("/v1/culture/items?section=poesie")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("@esempio.it", raw);

        var detail = await Json(await anon.GetAsync($"/v1/culture/{poem}"));
        Assert.Equal("quaderno", detail.GetProperty("origin").GetProperty("kind").GetString());
        var rights = detail.GetProperty("rights");
        Assert.Equal("La poesia è di Zzautore Segreto e dei suoi eredi fino al 2068.", rights.GetProperty("text").GetString());
        Assert.False(rights.GetProperty("free").GetBoolean());
        Assert.Equal(2068, rights.GetProperty("protectedUntil").GetInt32());
        Assert.Equal("CC BY-SA 4.0", rights.GetProperty("licence").GetString());
        Assert.Equal("erede, nipote", detail.GetProperty("insertedBy").GetProperty("relation").GetString());
        Assert.Equal(2, detail.GetProperty("verses").GetArrayLength());

        var authorId = await AuthorOf(poem);
        Assert.Equal(1, (await Json(await anon.GetAsync($"/v1/culture/authors/{authorId}"))).GetProperty("poems").GetArrayLength());
        Assert.Equal(1, (await Json(await anon.GetAsync("/v1/culture/authors"))).GetProperty("authors")[0].GetProperty("poemCount").GetInt32());
        Assert.Equal(1, (await Json(await anon.GetAsync("/v1/culture/items?section=poesie&q=segreto"))).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Json(await anon.GetAsync("/v1/culture"))).GetProperty("sections").GetProperty("poesie").GetInt32());
        // Ora l'autore si suggerisce, con il paese uguale in testa.
        var suggested = (await Json(await anna.GetAsync("/v1/culture/authors/suggest?name=ZZAUTORE%20segreto&place=luogosegreto"))).GetProperty("authors");
        Assert.Equal(1, suggested.GetArrayLength());
        Assert.True(suggested[0].GetProperty("samePlace").GetBoolean());
        // Chi non ha mostrato il nome è «una persona».
        var (muta, _) = await SignIn("muta", showName: false);
        var other = await Submit(muta, Rhyme(title: "[ESEMPIO] Altra"));
        await Approve(curatore, other);
        Assert.Equal("una persona", (await Json(await anon.GetAsync($"/v1/culture/{other}"))).GetProperty("insertedBy").GetProperty("name").GetString());
    }

    [Fact]
    public async Task La_traduzione_e_obbligatoria_per_ogni_riga_e_l_indovinello_vuole_la_risposta()
    {
        var (anna, _) = await SignIn("anna");
        var noTranslation = Poem();
        ((JsonArray)noTranslation["verses"]!)[1]!["translation"] = "  ";
        var errors = (await Json(await Post(anna, noTranslation))).GetProperty("errors").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("verses", errors);
        Assert.Equal("invalid_text", await Error(await Post(anna, noTranslation), HttpStatusCode.UnprocessableEntity));

        var rhyme = Rhyme();
        ((JsonArray)rhyme["verses"]!)[0]!.AsObject().Remove("translation");
        Assert.Equal("invalid_text", await Error(await Post(anna, rhyme), HttpStatusCode.UnprocessableEntity));

        var riddle = Riddles();
        ((JsonArray)riddle["riddles"]!)[0]!["answer"] = "";
        Assert.Equal("invalid_text", await Error(await Post(anna, riddle), HttpStatusCode.UnprocessableEntity));
        Assert.Equal("invalid_text", await Error(await Post(anna, Base("indovinelli", "[ESEMPIO] Senza", "nuorese", null)), HttpStatusCode.UnprocessableEntity));
        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.CultureItems.CountAsync());
    }

    [Fact]
    public async Task Il_consenso_e_obbligatorio_e_si_registra_con_data_e_versione()
    {
        var (anna, id) = await SignIn("anna");
        var without = Poem();
        without["consent"] = false;
        Assert.Equal("consent_required", await Error(await Post(anna, without), HttpStatusCode.UnprocessableEntity));
        without.Remove("consent");
        Assert.Equal("consent_required", await Error(await Post(anna, without), HttpStatusCode.UnprocessableEntity));

        var item = await Submit(anna, Poem());
        await using var db = _pg.NewDb();
        var row = await db.CultureItems.SingleAsync(i => i.Id == item);
        Assert.Equal(_clock.Now, row.RightsConsentAt);
        Assert.Equal(CultureContributions.ConsentVersion, row.RightsConsentVersion);
        Assert.Equal("CC BY-SA 4.0", row.License);
        Assert.Equal("contributo", row.SourceFile);
        Assert.Equal(id, row.SubmittedBy);
        Assert.False(row.Active);
        Assert.StartsWith("c-", item);
    }

    [Theory]
    [InlineData("altro", 1998, false)]     // vivo o morto da poco: serve la dichiarazione
    [InlineData("altro", null, false)]     // anno di morte mancante: non libero
    [InlineData("altro", 1956, false)]     // morto esattamente 70 anni fa
    [InlineData("altro", 1955, true)]      // 71 anni fa: libero
    [InlineData("altro", 1850, true)]
    [InlineData("autore", 1998, true)]
    [InlineData("erede", null, true)]
    [InlineData("permesso", 1956, true)]
    public async Task La_relazione_altro_vale_solo_per_un_autore_libero(string relation, int? died, bool accepted)
    {
        var (anna, _) = await SignIn("anna");
        var response = await Post(anna, Poem(NewAuthor(born: Math.Min(1921, (died ?? 1998) - 40), died: died), relation));
        if (accepted) Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        else Assert.Equal("rights_required", await Error(response, HttpStatusCode.UnprocessableEntity));
    }

    [Fact]
    public async Task L_anno_corrente_viene_dall_orologio()
    {
        var (anna, _) = await SignIn("anna");
        // Morto nel 1956: il 2026 non basta; dal primo gennaio 2027 (a Roma) sì.
        Assert.Equal("rights_required", await Error(await Post(anna, Poem(NewAuthor(died: 1956), "altro")), HttpStatusCode.UnprocessableEntity));
        _clock.Now = DateTimeOffset.Parse("2026-12-31T23:30:00Z");
        Assert.Equal(HttpStatusCode.Created, (await Post(anna, Poem(NewAuthor(died: 1956), "altro"))).StatusCode);
    }

    [Fact]
    public async Task La_relazione_e_i_dati_dell_autore_sono_controllati()
    {
        var (anna, _) = await SignIn("anna");
        async Task<string[]> Errors(JsonObject body) => (await Json(await Post(anna, body))).GetProperty("errors").EnumerateArray().Select(e => e.GetString()!).ToArray();
        var noRelation = Poem(); noRelation.Remove("relation");
        Assert.Contains("relation", await Errors(noRelation));
        Assert.Contains("relation", await Errors(Poem(relation: "zio")));
        Assert.Contains("born", await Errors(Poem(NewAuthor(born: 999))));
        Assert.Contains("born", await Errors(Poem(NewAuthor(born: 2027))));
        Assert.Contains("died", await Errors(Poem(NewAuthor(born: 1950, died: 1940))));
        Assert.Contains("newAuthor.name", await Errors(Poem(NewAuthor(name: "A<b>"))));
        Assert.Contains("title", await Errors(Poem(title: "Titolo {x} & \"y\"")));
        Assert.Contains("title", await Errors(Poem(title: "<script>")));
        var word = Poem(); word["relationWord"] = new string('x', 31);
        Assert.Contains("relationWord", await Errors(word));
        var bio = Poem(NewAuthor(bio: new string('x', 401)));
        Assert.Contains("bio", await Errors(bio));
        var both = Poem(); both["authorId"] = Guid.NewGuid();
        Assert.Contains("author", await Errors(both));
        var none = Poem(); none.Remove("newAuthor");
        Assert.Contains("author", await Errors(none));
        var topics = Poem(); topics["topics"] = new JsonArray("natura", "amore", "nostalgia", "fede-feste");
        Assert.Contains("topics", await Errors(topics));
        topics["topics"] = new JsonArray("calcio");
        Assert.Contains("topics", await Errors(topics));
        var printed = Poem(); printed["origin"] = new JsonObject { ["kind"] = "stampata" };
        Assert.Contains("origin", await Errors(printed));
        var rhyme = Rhyme(); rhyme["relation"] = "autore";
        Assert.Contains("author", await Errors(rhyme));
        Assert.Contains("kind", await Errors(Base("curiosita", "[ESEMPIO] x", "nuorese", null)));
        var many = Rhyme(); many["verses"] = new JsonArray(Enumerable.Range(0, 81).Select(i => (JsonNode)Verse("v" + i, "t" + i)).ToArray());
        Assert.Contains("verses", await Errors(many));
        // Una lingua che non c'è è un 404, e senza profilo completo non si scrive.
        Assert.Equal("not_found", await Error(await Post(anna, Poem(language: "klingon")), HttpStatusCode.NotFound));
        Assert.Equal("unauthorized", await Error(await Post(NewClient(), Poem()), HttpStatusCode.Unauthorized));
        var incomplete = NewClient();
        await Accesso.EntraAsync(incomplete, _mail, $"nuovo.{Guid.NewGuid():N}@esempio.it");
        Assert.Equal("profile_incomplete", await Error(await Post(incomplete, Poem()), HttpStatusCode.Forbidden));
    }

    [Fact]
    public async Task Un_autore_nuovo_con_la_chiave_di_uno_visibile_e_409_author_exists_e_si_puo_scegliere_per_id()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var first = await Submit(anna, Poem());
        var author = await AuthorOf(first);
        await Approve(curatore, first);

        var again = await Post(anna, Poem(NewAuthor(name: "  ZZAUTORE   segreto ", place: "luogosegreto"), title: "[ESEMPIO] Seconda"));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var body = await Json(again);
        Assert.Equal("author_exists", body.GetProperty("error").GetString());
        Assert.Equal(author, body.GetProperty("authorId").GetGuid());

        var chosen = Poem(title: "[ESEMPIO] Seconda"); chosen.Remove("newAuthor"); chosen["authorId"] = author;
        var second = await Submit(anna, chosen);
        Assert.Equal(author, await AuthorOf(second));
        // Un solo campo diverso (la nascita) è un altro autore.
        Assert.Equal(HttpStatusCode.Created, (await Post(anna, Poem(NewAuthor(born: 1922), title: "[ESEMPIO] Terza"))).StatusCode);
        // Un autore sconosciuto, o che non ha ancora una poesia approvata, non si sceglie.
        var unknown = Poem(title: "[ESEMPIO] Quarta"); unknown.Remove("newAuthor"); unknown["authorId"] = Guid.NewGuid();
        Assert.Equal("not_found", await Error(await Post(anna, unknown), HttpStatusCode.NotFound));
        var pendingAuthor = await AuthorOf((await Json(await anna.GetAsync("/v1/me/culture"))).GetProperty("items").EnumerateArray().First(i => i.GetProperty("title").GetString() == "[ESEMPIO] Terza").GetProperty("id").GetString()!);
        var hidden = Poem(title: "[ESEMPIO] Quinta"); hidden.Remove("newAuthor"); hidden["authorId"] = pendingAuthor;
        Assert.Equal("not_found", await Error(await Post(anna, hidden), HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task Un_autore_non_ancora_visibile_non_e_un_omonimo_e_si_riusa_in_silenzio()
    {
        var (anna, _) = await SignIn("anna");
        var (bruno, _) = await SignIn("bruno");
        var (curatore, _) = await SignIn("cura", curator: true);
        var first = await Submit(anna, Poem());
        // Un secondo inserimento dello stesso autore ancora invisibile non è un conflitto: l'autore è uno solo.
        var second = await Submit(bruno, Poem(title: "[ESEMPIO] Altra poesia"));
        Assert.Equal(await AuthorOf(first), await AuthorOf(second));
        await using (var db = _pg.NewDb()) Assert.Equal(1, await db.CultureAuthors.CountAsync());
        await Approve(curatore, first);
        // Un omonimo (altro paese) è visibile solo dopo l'approvazione della sua poesia.
        var homonym = await Submit(bruno, Poem(NewAuthor(place: "Altroluogo"), title: "[ESEMPIO] Omonimo"));
        var authorId = await AuthorOf(first);
        Assert.Empty((await Json(await NewClient().GetAsync($"/v1/culture/authors/{authorId}"))).GetProperty("homonyms").EnumerateArray());
        await Approve(curatore, homonym);
        Assert.Single((await Json(await NewClient().GetAsync($"/v1/culture/authors/{authorId}"))).GetProperty("homonyms").EnumerateArray());
    }

    [Fact]
    public async Task Il_suggerimento_degli_omonimi_e_solo_per_chi_ha_un_profilo_e_non_porta_autori_senza_poesie()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        await Approve(curatore, await Submit(anna, Poem()));
        await Approve(curatore, await Submit(anna, Poem(NewAuthor(place: "Altroluogo"), title: "[ESEMPIO] Omonimo")));
        await Submit(anna, Poem(NewAuthor(name: "Zzautore Segreto", place: "Terzo", born: 1930), title: "[ESEMPIO] Ancora in attesa"));
        var all = (await Json(await anna.GetAsync("/v1/culture/authors/suggest?name=zzautore%20segreto"))).GetProperty("authors");
        Assert.Equal(2, all.GetArrayLength());
        Assert.DoesNotContain(all.EnumerateArray(), a => a.GetProperty("place").GetString() == "Terzo");
        Assert.Equal(1, all[0].GetProperty("poemCount").GetInt32());
        var withPlace = (await Json(await anna.GetAsync("/v1/culture/authors/suggest?name=zzautore%20segreto&place=Luogosegreto"))).GetProperty("authors");
        Assert.Equal("Luogosegreto", withPlace[0].GetProperty("place").GetString());
        Assert.True(withPlace[0].GetProperty("samePlace").GetBoolean());
        Assert.False(withPlace[1].GetProperty("samePlace").GetBoolean());
        Assert.Equal(0, (await Json(await anna.GetAsync("/v1/culture/authors/suggest?name=z"))).GetProperty("authors").GetArrayLength());
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().GetAsync("/v1/culture/authors/suggest?name=zzautore")).StatusCode);
    }

    [Fact]
    public async Task Un_doppione_in_attesa_e_il_tetto_di_invii_all_ora()
    {
        var (anna, id) = await SignIn("anna");
        await Submit(anna, Rhyme());
        Assert.Equal("already_proposed", await Error(await Post(anna, Rhyme(title: " [ESEMPIO]  FILASTROCCA segreta ")), HttpStatusCode.Conflict));
        await using (var db = _pg.NewDb())
        {
            // Quanti ne servono per arrivare al tetto (uno c'è già).
            for (var i = 1; i < CultureContributions.MaxPerHour; i++)
                db.CultureItems.Add(new CultureItem
                {
                    Id = $"c-prova{i:D7}", Kind = CultureKinds.Rhyme, Title = $"[ESEMPIO] {i}", LanguageCode = "nuorese", Status = CultureStatus.Pending, Active = false, SubmittedBy = id,
                    SubmittedAt = _clock.Now.AddMinutes(-5), SourceFile = "contributo", SourceAuthor = "Contributo", SourceWork = "x", SourceYear = 2026, License = "CC BY-SA 4.0",
                    RightsConsentAt = _clock.Now, RightsConsentVersion = "v", LoadedAt = _clock.Now, UpdatedAt = _clock.Now,
                });
            await db.SaveChangesAsync();
        }
        Assert.Equal("too_many_requests", await Error(await Post(anna, Rhyme(title: "[ESEMPIO] Una in più")), HttpStatusCode.TooManyRequests));
        // Passata l'ora si riparte.
        _clock.Now = _clock.Now.AddHours(1).AddMinutes(1);
        Assert.Equal(HttpStatusCode.Created, (await Post(anna, Rhyme(title: "[ESEMPIO] Una in più"))).StatusCode);
    }

    // ---- ritiro, modifica, cancellazione dell'account ---------------------------------------

    [Fact]
    public async Task Si_ritira_o_si_corregge_solo_il_proprio_contributo_in_attesa()
    {
        var (anna, _) = await SignIn("anna");
        var (bruno, _) = await SignIn("bruno");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Poem());
        // Di un altro è come se non esistesse.
        Assert.Equal(HttpStatusCode.NotFound, (await bruno.DeleteAsync($"/v1/culture/contributions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bruno.PutAsJsonAsync($"/v1/culture/contributions/{id}", Poem())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bruno.GetAsync($"/v1/culture/contributions/{id}")).StatusCode);

        // La correzione cambia testo e autore (quello vecchio, non più usato, sparisce).
        var oldAuthor = await AuthorOf(id);
        var edit = Poem(NewAuthor(name: "Zzaltro Segreto"), title: "[ESEMPIO] Titolo Corretto Segreto");
        edit["verses"] = new JsonArray(Verse("[ESEMPIO] nuovo verso", "[ESEMPIO] nuova riga"));
        Assert.Equal(HttpStatusCode.NoContent, (await anna.PutAsJsonAsync($"/v1/culture/contributions/{id}", edit)).StatusCode);
        var shown = await Json(await anna.GetAsync($"/v1/culture/contributions/{id}"));
        Assert.Equal("[ESEMPIO] Titolo Corretto Segreto", shown.GetProperty("title").GetString());
        Assert.Equal(1, shown.GetProperty("verses").GetArrayLength());
        Assert.Equal("Zzaltro Segreto", shown.GetProperty("newAuthor").GetProperty("name").GetString());
        await using (var db = _pg.NewDb())
        {
            Assert.False(await db.CultureAuthors.AnyAsync(a => a.Id == oldAuthor));
            Assert.Equal(1, await db.CultureAuthors.CountAsync());
        }
        var other = Rhyme(); Assert.Equal("kind", (await Json(await anna.PutAsJsonAsync($"/v1/culture/contributions/{id}", other))).GetProperty("errors")[0].GetString());
        var noConsent = Poem(); noConsent["consent"] = false;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await anna.PutAsJsonAsync($"/v1/culture/contributions/{id}", noConsent)).StatusCode);

        // Ritirato: non si vede più, non si ritira due volte, non si corregge.
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"/v1/culture/contributions/{id}")).StatusCode);
        Assert.Equal("not_pending", await Error(await anna.DeleteAsync($"/v1/culture/contributions/{id}"), HttpStatusCode.Conflict));
        Assert.Equal("not_pending", await Error(await anna.PutAsJsonAsync($"/v1/culture/contributions/{id}", Poem()), HttpStatusCode.Conflict));
        Assert.Equal("withdrawn", (await Json(await anna.GetAsync("/v1/me/culture"))).GetProperty("items")[0].GetProperty("status").GetString());
        await AssertInvisible(id, await AuthorOf(id));
        // Il curatore non lo trova più in coda e non può approvarlo.
        Assert.Equal(0, (await Json(await curatore.GetAsync("/v1/review/culture?language=nuorese"))).GetProperty("remaining").GetInt32());
        Assert.Equal("already_decided", await Error(await curatore.ApproveCulture(id, new { }), HttpStatusCode.Conflict));
        // Un contributo già approvato non si ritira da sé.
        var kept = await Submit(anna, Rhyme(title: "[ESEMPIO] Tenuta"));
        await Approve(curatore, kept);
        Assert.Equal("not_pending", await Error(await anna.DeleteAsync($"/v1/culture/contributions/{kept}"), HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Cancellando_l_account_i_contributi_in_attesa_si_ritirano_e_quelli_approvati_restano_senza_nome()
    {
        var (anna, id) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var approved = await Submit(anna, Poem());
        var rhyme = await Submit(anna, Rhyme());
        await Approve(curatore, approved);
        var detail = await NewClient().GetAsync($"/v1/culture/{approved}");
        Assert.NotEqual(JsonValueKind.Null, (await Json(detail)).GetProperty("insertedBy").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync("/v1/me")).StatusCode);
        await using var db = _pg.NewDb();
        Assert.Equal(CultureStatus.Withdrawn, (await db.CultureItems.SingleAsync(i => i.Id == rhyme)).Status);
        var kept = await db.CultureItems.SingleAsync(i => i.Id == approved);
        Assert.Equal(CultureStatus.Approved, kept.Status);
        Assert.Null(kept.SubmittedBy);
        Assert.Null(kept.RelationWord);
        var after = await Json(await NewClient().GetAsync($"/v1/culture/{approved}"));
        Assert.Equal(JsonValueKind.Null, after.GetProperty("insertedBy").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await Json(await NewClient().GetAsync("/v1/culture/items?section=poesie"))).GetProperty("items")[0].GetProperty("insertedBy").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/culture/{rhyme}")).StatusCode);
        Assert.Equal(0, (await Json(await NewClient().GetAsync("/v1/culture/items?section=filastrocche"))).GetProperty("total").GetInt32());
    }

    // ---- il curatore -------------------------------------------------------------------------

    [Fact]
    public async Task Decide_solo_il_curatore_della_lingua_e_mai_il_proprio_contributo()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var (altraLingua, _) = await SignIn("algh", curator: true, language: "algherese");
        var id = await Submit(anna, Poem());

        // Senza permesso: anna (autrice, non curatrice), un curatore di un'altra lingua, un anonimo.
        foreach (var other in new[] { anna, altraLingua })
        {
            Assert.Equal("not_a_curator", await Error(await other.GetAsync($"/v1/review/culture/{id}"), HttpStatusCode.Forbidden));
            Assert.Equal("not_a_curator", await Error(await other.ApproveCulture(id, new { }), HttpStatusCode.Forbidden));
            Assert.Equal("not_a_curator", await Error(await other.PostAsJsonAsync($"/v1/review/culture/{id}/reject", new { reason = "no" }), HttpStatusCode.Forbidden));
        }
        Assert.Equal("not_a_curator", await Error(await altraLingua.GetAsync("/v1/review/culture?language=nuorese"), HttpStatusCode.Forbidden));
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().GetAsync("/v1/review/culture?language=nuorese")).StatusCode);
        await AssertInvisible(id, await AuthorOf(id));

        var queue = (await Json(await curatore.GetAsync("/v1/review/culture?language=nuorese"))).GetProperty("items");
        Assert.Equal(id, queue[0].GetProperty("id").GetString());
        Assert.False(queue[0].GetProperty("mine").GetBoolean());
        var review = await Json(await curatore.GetAsync($"/v1/review/culture/{id}"));
        Assert.Equal("erede", review.GetProperty("relation").GetString());
        Assert.True(review.GetProperty("author").GetProperty("isNew").GetBoolean());
        Assert.Equal(CultureContributions.ConsentVersion, review.GetProperty("consentVersion").GetString());
        Assert.Equal(2068, review.GetProperty("rights").GetProperty("protectedUntil").GetInt32());

        // Un curatore che inserisce una poesia non la può approvare (né rifiutare), nemmeno se è l'unico.
        var mine = await Submit(curatore, Poem(NewAuthor(name: "Zzmio Segreto"), title: "[ESEMPIO] Mia"));
        Assert.True((await Json(await curatore.GetAsync("/v1/review/culture?language=nuorese"))).GetProperty("items").EnumerateArray().First(i => i.GetProperty("id").GetString() == mine).GetProperty("mine").GetBoolean());
        Assert.Equal("own_contribution", await Error(await curatore.ApproveCulture(mine, new { }), HttpStatusCode.Forbidden));
        Assert.Equal("own_contribution", await Error(await curatore.PostAsJsonAsync($"/v1/review/culture/{mine}/reject", new { reason = "no" }), HttpStatusCode.Forbidden));
        await using (var db = _pg.NewDb()) Assert.Equal(CultureStatus.Pending, (await db.CultureItems.SingleAsync(i => i.Id == mine)).Status);
        // Lo approva un altro curatore.
        var (secondo, _) = await SignIn("cura2", curator: true);
        await Approve(secondo, mine);
    }

    [Fact]
    public async Task Si_approva_anche_senza_correzioni_e_senza_corpo()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Rhyme(kind: "ninna-nanna"));
        // Senza corpo non si sa quale testo si è letto: non si approva.
        Assert.Equal("contribution_changed", await Error(await curatore.PostAsync($"/v1/review/culture/{id}/approve", null), HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.ApproveCulture(id)).StatusCode);
        var detail = await Json(await NewClient().GetAsync($"/v1/culture/{id}"));
        Assert.Equal("ninna-nanna", detail.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("insertedBy").GetProperty("relation").ValueKind);
        Assert.StartsWith("Testo della tradizione", detail.GetProperty("rights").GetProperty("text").GetString());
        Assert.Equal(1, (await Json(await NewClient().GetAsync("/v1/culture/items?section=filastrocche&kind=ninna-nanna"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Un_testo_cambiato_dopo_la_lettura_non_si_approva()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Rhyme());
        var letto = (await Json(await curatore.GetAsync($"/v1/review/culture/{id}"))).GetProperty("updatedAt").GetString();
        _clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.PutAsJsonAsync($"/v1/culture/contributions/{id}", Rhyme(title: "[ESEMPIO] Cambiata"))).StatusCode);
        Assert.Equal("contribution_changed", await Error(await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/approve", new { updatedAt = letto }), HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.ApproveCulture(id)).StatusCode);
    }

    [Fact]
    public async Task Il_rifiuto_vuole_un_motivo_che_arriva_a_chi_ha_inserito_e_l_elemento_resta_invisibile()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Poem());
        Assert.Equal("reason_required", await Error(await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/reject", new { reason = "  " }), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/reject", new { reason = "[ESEMPIO] Manca la fonte." })).StatusCode);
        var mine = (await Json(await anna.GetAsync("/v1/me/culture"))).GetProperty("items")[0];
        Assert.Equal("rejected", mine.GetProperty("status").GetString());
        Assert.Equal("[ESEMPIO] Manca la fonte.", mine.GetProperty("reason").GetString());
        Assert.Equal("already_decided", await Error(await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/reject", new { reason = "x" }), HttpStatusCode.Conflict));
        await AssertInvisible(id, await AuthorOf(id));
        // L'autore del rifiutato non resta come omonimo né come suggerimento.
        Assert.Equal(0, (await Json(await anna.GetAsync("/v1/culture/authors/suggest?name=Zzautore%20Segreto"))).GetProperty("authors").GetArrayLength());
        await using var db = _pg.NewDb();
        Assert.Contains(await db.StaffActions.Select(a => a.Kind).ToListAsync(), k => k == StaffActionKinds.CultureRejected);
    }

    [Fact]
    public async Task Approvando_il_curatore_corregge_e_l_unione_con_un_autore_esistente_e_sempre_esplicita()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var first = await Submit(anna, Poem());
        await Approve(curatore, first);
        var existing = await AuthorOf(first);

        // Una seconda poesia con un autore «nuovo» scritto male: lo stesso, ma nessuna unione automatica.
        var second = await Submit(anna, Poem(NewAuthor(name: "Zzautore Segreto", place: "Luogosegreto", born: 1920), title: "[ESEMPIO] Seconda"));
        var secondAuthor = await AuthorOf(second);
        Assert.NotEqual(existing, secondAuthor);
        // Le correzioni che portano alla stessa chiave di un altro autore: 409 con l'id, e non si scrive niente.
        var clash = await curatore.ApproveCulture(second, new { author = new { born = 1921 }, title = "[ESEMPIO] Seconda corretta" });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        var body = await Json(clash);
        Assert.Equal("author_exists", body.GetProperty("error").GetString());
        Assert.Equal(existing, body.GetProperty("authorId").GetGuid());
        await using (var db = _pg.NewDb())
        {
            var row = await db.CultureItems.SingleAsync(i => i.Id == second);
            Assert.Equal(CultureStatus.Pending, row.Status);
            Assert.Equal("[ESEMPIO] Seconda", row.Title);
            Assert.Equal(1920, (await db.CultureAuthors.SingleAsync(a => a.Id == secondAuthor)).BornYear);
        }
        // L'unione è un gesto: si indica l'autore e quello creato per errore sparisce.
        Assert.Equal("invalid_author", await Error(await curatore.ApproveCulture(second, new { mergeInto = Guid.NewGuid() }), HttpStatusCode.UnprocessableEntity));
        await Approve(curatore, second, new { mergeInto = existing, title = "[ESEMPIO] Seconda corretta", verses = new[] { new { text = "[ESEMPIO] verso corretto", translation = "[ESEMPIO] riga corretta" } }, topics = new[] { "amore", "nostalgia" } });
        await using (var db = _pg.NewDb())
        {
            Assert.Equal(existing, (await db.CultureItems.SingleAsync(i => i.Id == second)).AuthorId);
            Assert.False(await db.CultureAuthors.AnyAsync(a => a.Id == secondAuthor));
        }
        var detail = await Json(await NewClient().GetAsync($"/v1/culture/{second}"));
        Assert.Equal("[ESEMPIO] Seconda corretta", detail.GetProperty("title").GetString());
        Assert.Equal("[ESEMPIO] verso corretto", detail.GetProperty("verses")[0].GetProperty("text").GetString());
        Assert.Equal(["nostalgia", "amore"], detail.GetProperty("topics").EnumerateArray().Select(t => t.GetProperty("key").GetString()!).ToArray());
        Assert.Equal(2, (await Json(await NewClient().GetAsync($"/v1/culture/authors/{existing}"))).GetProperty("poems").GetArrayLength());
        // Le correzioni sono controllate come all'inserimento.
        var third = await Submit(anna, Rhyme(title: "[ESEMPIO] Terza"));
        Assert.Equal("invalid_text", await Error(await curatore.ApproveCulture(third, new { verses = new[] { new { text = "[ESEMPIO] senza traduzione", translation = "" } } }), HttpStatusCode.UnprocessableEntity));
        Assert.Equal("invalid_text", await Error(await curatore.ApproveCulture(third, new { mergeInto = existing }), HttpStatusCode.UnprocessableEntity));
        // Un autore già pubblico non si cambia passando da un contributo.
        var chosen = Poem(title: "[ESEMPIO] Quarta");
        chosen.Remove("newAuthor");
        chosen["authorId"] = existing;
        var fourth = await Submit(anna, chosen);
        Assert.Equal("author_not_editable", await Error(await curatore.ApproveCulture(fourth, new { author = new { name = "Altro Nome" } }), HttpStatusCode.UnprocessableEntity));
    }

    [Fact]
    public async Task Le_correzioni_ai_diritti_sono_ricontrollate_e_i_dati_dell_autore_si_correggono()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        // «Altro» con un autore morto nel 1950: libero. Il curatore scopre che è morto nel 1990: non lo è più.
        var id = await Submit(anna, Poem(NewAuthor(died: 1950), "altro"));
        Assert.Equal("rights_required", await Error(await curatore.ApproveCulture(id, new { author = new { died = 1990 } }), HttpStatusCode.UnprocessableEntity));
        await using (var db = _pg.NewDb()) Assert.Equal(CultureStatus.Pending, (await db.CultureItems.SingleAsync(i => i.Id == id)).Status);
        await Approve(curatore, id, new { author = new { bio = "", name = "Zzautore Segreto Corretto" } });
        var authorId = await AuthorOf(id);
        var author = await Json(await NewClient().GetAsync($"/v1/culture/authors/{authorId}"));
        Assert.Equal("Zzautore Segreto Corretto", author.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, author.GetProperty("bio").ValueKind);
        Assert.True((await Json(await NewClient().GetAsync($"/v1/culture/{id}"))).GetProperty("rights").GetProperty("free").GetBoolean());
        await using var db2 = _pg.NewDb();
        Assert.Equal(StaffActionKinds.CultureApproved, await db2.StaffActions.Where(a => a.Detail!.Contains(id)).Select(a => a.Kind).SingleAsync());
    }

    [Fact]
    public async Task Un_autore_vivo_mostra_chi_era_solo_con_il_permesso_di_chi_inserisce()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var hidden = NewAuthor(died: null); hidden["showBio"] = false;
        var shown = NewAuthor(name: "Zzaltra Segreto", died: null); shown["showBio"] = true;
        var a = await Submit(anna, Poem(hidden, "autore", "[ESEMPIO] Nascosta"));
        var b = await Submit(anna, Poem(shown, "autore", "[ESEMPIO] Mostrata"));
        await Approve(curatore, a); await Approve(curatore, b);
        var anon = NewClient();
        var h = await Json(await anon.GetAsync($"/v1/culture/authors/{await AuthorOf(a)}"));
        Assert.Equal(JsonValueKind.Null, h.GetProperty("bio").ValueKind);
        var s = await Json(await anon.GetAsync($"/v1/culture/authors/{await AuthorOf(b)}"));
        Assert.Equal("[ESEMPIO] Faceva il pastore.", s.GetProperty("bio").GetString());
        var detail = await Json(await anon.GetAsync($"/v1/culture/{a}"));
        Assert.Equal("l'autore", detail.GetProperty("insertedBy").GetProperty("relation").GetString());
        Assert.Contains("ancora protetta", detail.GetProperty("rights").GetProperty("text").GetString());
    }

    [Fact]
    public async Task Si_segnala_solo_ciò_che_e_pubblico_e_il_curatore_decide_o_toglie()
    {
        var (anna, _) = await SignIn("anna");
        var (bruno, _) = await SignIn("bruno");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Rhyme());
        // In attesa non si segnala: per il pubblico non esiste.
        Assert.Equal(HttpStatusCode.NotFound, (await bruno.PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "other" })).StatusCode);
        await Approve(curatore, id);
        Assert.Equal("invalid_reason", await Error(await bruno.PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "boh" }), HttpStatusCode.UnprocessableEntity));
        Assert.Equal(HttpStatusCode.NoContent, (await bruno.PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "rights", note = "[ESEMPIO] non è sua" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await bruno.PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "rights" })).StatusCode);   // ripetere non ne aggiunge
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "other" })).StatusCode);
        await using (var db = _pg.NewDb()) Assert.Equal(1, await db.CultureReports.CountAsync());

        var queue = (await Json(await curatore.GetAsync("/v1/review/culture/reports?language=nuorese"))).GetProperty("items");
        Assert.Equal(1, queue.GetArrayLength());
        Assert.Equal("rights", queue[0].GetProperty("items")[0].GetProperty("reason").GetString());
        Assert.Equal(1, (await Json(await curatore.GetAsync($"/v1/review/culture/{id}"))).GetProperty("openReports").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.PostAsync($"/v1/review/culture/{id}/reports/close", null)).StatusCode);
        Assert.Equal("already_closed", await Error(await curatore.PostAsync($"/v1/review/culture/{id}/reports/close", null), HttpStatusCode.Conflict));

        // Tolto con un motivo: sparisce da tutto e chi l'ha inserito legge perché.
        await bruno.PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "offensive" });
        Assert.Equal("reason_required", await Error(await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/remove", new { reason = "" }), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/remove", new { reason = "[ESEMPIO] Non va bene." })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/culture/{id}")).StatusCode);
        var mine = (await Json(await anna.GetAsync("/v1/me/culture"))).GetProperty("items")[0];
        Assert.Equal("removed", mine.GetProperty("status").GetString());
        Assert.Equal("[ESEMPIO] Non va bene.", mine.GetProperty("reason").GetString());
        Assert.Equal(0, (await Json(await curatore.GetAsync("/v1/review/culture/reports?language=nuorese"))).GetProperty("items").GetArrayLength());
        Assert.Equal("not_approved", await Error(await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/remove", new { reason = "x" }), HttpStatusCode.Conflict));
        Assert.Equal(0, (await Json(await NewClient().GetAsync("/v1/culture"))).GetProperty("sections").GetProperty("filastrocche").GetInt32());
    }

    [Fact]
    public async Task Il_caricamento_dei_file_non_tocca_i_contributi_e_rifiuta_gli_id_dei_contributi()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Rhyme());
        await Approve(curatore, id);
        var dir = Directory.CreateTempSubdirectory("cultura-contributi-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "vuoto.json"), """{"fonte":{"autore":"[ESEMPIO] A","opera":"[ESEMPIO] O","anno":1894,"licenza":"pubblico dominio"},"elementi":[]}""");
            await using (var db = _pg.NewDb()) await new Limbas.Infrastructure.Macondo.CultureLoader(db, TimeProvider.System).LoadAsync(Path.Combine(dir, "vuoto.json"));
            Assert.Equal(HttpStatusCode.OK, (await NewClient().GetAsync($"/v1/culture/{id}")).StatusCode);
            File.WriteAllText(Path.Combine(dir, "id.json"), $$"""{"fonte":{"autore":"[ESEMPIO] A","opera":"[ESEMPIO] O","anno":1894,"licenza":"pubblico dominio"},"elementi":[{"id":"c-abc","tipo":"filastrocca","titolo":"[ESEMPIO] x","lingua":"nuorese","versi":[["a","b"]],"fonte":{"pagina":1,"immagine":"https://esempio.invalid/p"},"verificato":true}]}""");
            await using var db2 = _pg.NewDb();
            await Assert.ThrowsAnyAsync<Exception>(() => new Limbas.Infrastructure.Macondo.CultureLoader(db2, TimeProvider.System).LoadAsync(Path.Combine(dir, "id.json")));
        }
        finally { Directory.Delete(dir, true); }
    }
    // ---- paese e lingua devono combaciare ----------------------------------------------------

    private static async Task<JsonElement> Mismatch(HttpResponseMessage r, string place, string expected, string language)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var j = await Json(r);
        Assert.Equal("place_language_mismatch", j.GetProperty("error").GetString());
        Assert.Equal(place, j.GetProperty("place").GetString());
        Assert.Equal(expected, j.GetProperty("expected").GetString());
        Assert.Equal(language, j.GetProperty("language").GetString());
        return j;
    }

    [Fact]
    public async Task Un_contributo_con_un_comune_dell_elenco_vuole_la_sua_lingua_in_invio_e_in_correzione()
    {
        var (anna, _) = await SignIn("anna");
        var wrong = Rhyme(); wrong["language"] = "sdc"; wrong["place"] = " nuoro ";
        var j = await Mismatch(await Post(anna, wrong), "Nuoro", "nuorese", "sdc");
        Assert.Equal(["nuorese"], j.GetProperty("accepted").EnumerateArray().Select(a => a.GetString()));

        // Una seconda lingua documentata va bene; un luogo che non è un comune e nessun luogo restano accettati come prima.
        var gallurese = Rhyme(); gallurese["language"] = "sdn"; gallurese["place"] = "Olbia";
        var id = await Submit(anna, gallurese);
        var sassarese = Rhyme(); sassarese["language"] = "sdc"; sassarese["place"] = "Olbia";
        await Mismatch(await Post(anna, sassarese), "Olbia", "src", "sdc");
        var free = Rhyme(); free["place"] = "Luogosegreto";
        Assert.Equal(HttpStatusCode.Created, (await Post(anna, free)).StatusCode);
        var none = Rhyme(); none["place"] = null; none["title"] = "[ESEMPIO] Senza paese";
        Assert.Equal(HttpStatusCode.Created, (await Post(anna, none)).StatusCode);

        // La correzione propria passa dalla stessa regola.
        var edit = Rhyme(); edit["language"] = "sdc"; edit["place"] = "Nuoro";
        await Mismatch(await anna.PutAsJsonAsync($"/v1/culture/contributions/{id}", edit), "Nuoro", "nuorese", "sdc");
        var fixedEdit = Rhyme(title: "[ESEMPIO] Filastrocca Corretta"); fixedEdit["language"] = "nuorese"; fixedEdit["place"] = "Nuoro";
        Assert.Equal(HttpStatusCode.NoContent, (await anna.PutAsJsonAsync($"/v1/culture/contributions/{id}", fixedEdit)).StatusCode);
    }

    [Fact]
    public async Task Il_curatore_che_corregge_un_contributo_vecchio_in_disaccordo_cambia_il_paese_solo_d_accordo()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var old = await Submit(anna, Rhyme());
        var other = await Submit(anna, Rhyme(title: "[ESEMPIO] Altra Filastrocca Segreta"));
        var same = await Submit(anna, Rhyme(title: "[ESEMPIO] Filastrocca Con Lo Stesso Paese"));
        var lower = await Submit(anna, Rhyme(title: "[ESEMPIO] Filastrocca Con Il Paese In Minuscolo"));
        // Scritti prima della regola: lingua nuorese e paese sassarese.
        await using (var db = _pg.NewDb()) await db.CultureItems.Where(i => i.Id == old || i.Id == other || i.Id == same || i.Id == lower).ExecuteUpdateAsync(u => u.SetProperty(i => i.Place, "Sassari"));

        await Mismatch(await curatore.ApproveCulture(other, new { place = "Sorso" }), "Sorso", "sdc", "nuorese");
        // Un paese uguale a quello salvato non è un cambio: la correzione del solo titolo passa.
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.ApproveCulture(old, new { title = "[ESEMPIO] Titolo corretto" })).StatusCode);
        // Lo stesso paese rimandato (anche in un'altra grafia) non è un cambio, e la regola non lo ferma.
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.ApproveCulture(same, new { title = "[ESEMPIO] Filastrocca Con Lo Stesso Paese Corretta", place = "Sassari" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.ApproveCulture(lower, new { place = " sassari " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.ApproveCulture(other, new { place = "Nuoro" })).StatusCode);
        await using var check = _pg.NewDb();
        Assert.Equal("Nuoro", (await check.CultureItems.SingleAsync(i => i.Id == other)).Place);
        Assert.Equal("Sassari", (await check.CultureItems.SingleAsync(i => i.Id == old)).Place);
    }
}

/// <summary>Con la cache accesa: approvare rifà subito la panoramica (le altre rotte non sono in cache).</summary>
[Collection("pg-cultura")]
public class CulturaContributiCacheTests(PostgresFixture pg) : IDisposable
{
    private readonly CulturaContributiTests _inner = new(pg, cacheSeconds: "300");
    public void Dispose() => _inner.Dispose();

    [Fact]
    public async Task Approvare_o_togliere_rifa_subito_la_panoramica_in_cache() => await _inner.PanoramicaInCache();
}
