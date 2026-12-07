// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Un database tutto suo: home e ricerca contano su tutto l'archivio, gli altri test lo riempirebbero.</summary>
[CollectionDefinition("pg-public")]
public class PgPublicCollection : ICollectionFixture<PostgresFixture>;

public class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

[Collection("pg-public")]
public class PublicApiTests : IDisposable
{
    private static readonly Guid Macondo = new("00000000-0000-0000-0000-00000000a001");
    private static readonly Guid Archivio = new("00000000-0000-0000-0000-00000000a002");

    private readonly PostgresFixture _pg;
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
    private readonly WebApplicationFactory<Program> _factory;

    public PublicApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString,
                ["Web:BaseUrl"] = "http://limbas.localhost",
                ["RateLimits:PublicPerMinute"] = "10000",
            }));
            b.ConfigureServices(s => s.AddSingleton<TimeProvider>(_clock));
        });
        using var db = pg.NewDb();
        db.Database.ExecuteSqlRaw("""
            TRUNCATE limbas.supports, limbas.skips, limbas.proposal_events, limbas.proposals, limbas.unit_keys, limbas.units,
                     limbas.sessions, limbas.login_tokens, limbas.curators, limbas.external_logins, limbas.users CASCADE;
            UPDATE limbas.languages SET "OpenForProposals" = ("Code" = 'sdc');
            """);
    }

    public void Dispose() => _factory.Dispose();

    // ---- aiuti ----------------------------------------------------------------------------

    private DateTimeOffset Now => _clock.Now;

    private Guid User(string? nickname, bool showName = true, bool suspended = false)
    {
        using var db = _pg.NewDb();
        var u = new User
        {
            Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@prova.it", Nickname = nickname, ShowName = showName, IsSuspended = suspended,
            ConsentAt = Now, ConsentVersion = "1", CreatedAt = Now, EmailConfirmedAt = Now,
        };
        db.Users.Add(u);
        db.SaveChanges();
        return u.Id;
    }

    private Guid Unit(string text, string category = "verbo", Guid? project = null, bool active = true)
    {
        using var db = _pg.NewDb();
        var u = new Unit { Id = Guid.NewGuid(), ProjectId = project ?? Archivio, Text = text, Context = category, Section = "Verbi", Priority = 1, Active = active };
        db.Units.Add(u);
        db.SaveChanges();
        return u.Id;
    }

    private Guid Form(Guid unit, string text, ProposalStatus status = ProposalStatus.Approved, Guid? author = null,
        DateTimeOffset? decided = null, string language = "sdc", string? place = null, bool nameHidden = false, bool variant = true)
    {
        using var db = _pg.NewDb();
        var p = new Proposal
        {
            Id = Guid.NewGuid(), UnitId = unit, LanguageCode = language, Text = text, AuthorId = author,
            Origin = author is null ? ProposalOrigin.Import : ProposalOrigin.User, Status = status,
            CreatedAt = Now.AddDays(-40), DecidedAt = status == ProposalStatus.Pending ? null : decided ?? Now.AddHours(-1),
            Place = place, AuthorNameHidden = nameHidden, IsVariant = variant,
        };
        db.Proposals.Add(p);
        db.SaveChanges();
        return p.Id;
    }

    private async Task<(HttpResponseMessage Res, JsonElement Json, string Raw)> Get(string url)
    {
        var res = await _factory.CreateClient().GetAsync(url);
        var raw = await res.Content.ReadAsStringAsync();
        return (res, JsonDocument.Parse(raw).RootElement.Clone(), raw);
    }

    private Task<(HttpResponseMessage Res, JsonElement Json, string Raw)> Home() => Get("/v1/home");

    private static string[] Strings(JsonElement arr, string prop) => arr.EnumerateArray().Select(e => e.GetProperty(prop).GetString()!).ToArray();

    // ---- home -----------------------------------------------------------------------------

    [Fact]
    public async Task Home_anonima_con_cache_pubblica_di_60_secondi()
    {
        var (res, json, _) = await Home();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("public, max-age=60", res.Headers.CacheControl!.ToString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("featured").ValueKind);
        Assert.Equal(0, json.GetProperty("counts").GetProperty("words").GetInt32());
        Assert.Empty(json.GetProperty("latest").EnumerateArray());
    }

    [Fact]
    public async Task Le_proposte_non_approvate_non_escono_mai()
    {
        var a = User("Anna");
        var essere = Unit("essere");
        Form(essere, "esse", author: a);
        var avere = Unit("avere");
        Form(avere, "segreta-attesa", ProposalStatus.Pending, a);
        Form(avere, "segreta-rifiutata", ProposalStatus.Rejected, a);
        Form(avere, "segreta-ritirata", ProposalStatus.Withdrawn, a);
        Form(avere, "segreta-superata", ProposalStatus.Superseded, a);
        var spenta = Unit("spenta", active: false);
        Form(spenta, "segreta-spenta", author: a);

        var (_, json, raw) = await Home();
        Assert.DoesNotContain("segreta", raw);
        var counts = json.GetProperty("counts");
        Assert.Equal(1, counts.GetProperty("words").GetInt32());
        Assert.Equal(1, counts.GetProperty("forms").GetInt32());
        Assert.Equal(1, counts.GetProperty("contributors").GetInt32());
        Assert.Equal(["esse"], Strings(json.GetProperty("latest"), "text"));
        Assert.Equal("essere", json.GetProperty("featured").GetProperty("italian").GetString());
        // in classifica conta il lavoro approvato, anche su una parola poi spenta (il testo non esce)
        Assert.Equal(2, json.GetProperty("leaderboard").GetProperty("all")[0].GetProperty("approved").GetInt32());

        var (_, search, sraw) = await Get("/v1/search?q=segreta");
        Assert.Equal(0, search.GetProperty("total").GetInt32());
        (_, _, sraw) = await Get("/v1/search?q=avere");
        Assert.DoesNotContain("segreta", sraw);
        Assert.Contains("\"forms\":[]", sraw);
    }

    [Fact]
    public async Task Contributori_contano_tutti_anche_senza_nome_e_su_entrambi_i_progetti()
    {
        var visibile = User("Bea");
        var nascosto = User("Ciro", showName: false);
        var senzaNome = User(null);
        var soloMacondo = User("Dario");
        Form(Unit("uno"), "unu", author: visibile);
        Form(Unit("due"), "dui", author: nascosto);
        Form(Unit("tre"), "tre", author: senzaNome);
        Form(Unit("Ciao", "", Macondo), "Ciao a te", author: soloMacondo, variant: false);
        Form(Unit("quattro"), "battoru", ProposalStatus.Pending, User("Eva"));
        Form(Unit("cinque"), "chimbe");     // importata, senza autore

        var (_, json, _) = await Home();
        Assert.Equal(4, json.GetProperty("counts").GetProperty("contributors").GetInt32());
        Assert.Equal(4, json.GetProperty("counts").GetProperty("words").GetInt32());   // Macondo non conta fra le parole
    }

    [Fact]
    public async Task Classifica_esclude_i_nomi_nascosti_e_non_espone_email_ne_id()
    {
        var ok = User("Visibile");
        var noShow = User("NonMostra", showName: false);
        var sospeso = User("Sospeso", suspended: true);
        var senzaSoprannome = User(null);
        var nascostaSulla = User("Nascosta");
        foreach (var (u, i) in new[] { ok, noShow, sospeso, senzaSoprannome }.Select((u, i) => (u, i)))
            Form(Unit($"parola{i}"), $"forma{i}", author: u);
        Form(Unit("parola9"), "forma9", author: nascostaSulla, nameHidden: true);

        var (_, json, raw) = await Home();
        var lb = json.GetProperty("leaderboard");
        Assert.Equal(["Visibile"], Strings(lb.GetProperty("all"), "name"));
        Assert.Equal(["Visibile"], Strings(lb.GetProperty("month"), "name"));
        foreach (var id in new[] { ok, noShow, sospeso, senzaSoprannome, nascostaSulla })
            Assert.DoesNotContain(id.ToString(), raw);
        Assert.DoesNotContain("@prova.it", raw);
        Assert.DoesNotContain("NonMostra", raw);
        Assert.DoesNotContain("Sospeso", raw);
        Assert.DoesNotContain("Nascosta", raw);
    }

    [Fact]
    public async Task Classifica_del_mese_solare_corrente_e_di_sempre_con_ordine()
    {
        var anna = User("anna");
        var bruno = User("Bruno");
        var carla = User("Carla");
        var monthStart = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        // Anna: 3 di novembre, 1 di dicembre. Bruno: 2 di dicembre (una su Macondo). Carla: 2 di dicembre.
        for (var i = 0; i < 3; i++) Form(Unit($"nov{i}"), $"n{i}", author: anna, decided: monthStart.AddSeconds(-1 - i));
        Form(Unit("dic-a"), "da", author: anna, decided: monthStart);
        Form(Unit("dic-b1"), "db1", author: bruno, decided: monthStart.AddDays(3));
        Form(Unit("Frase", "", Macondo), "Frasi", author: bruno, decided: monthStart.AddDays(4), variant: false);
        Form(Unit("dic-c1"), "dc1", author: carla, decided: monthStart.AddDays(5));
        Form(Unit("dic-c2"), "dc2", author: carla, decided: monthStart.AddDays(6));

        var lb = (await Home()).Json.GetProperty("leaderboard");
        Assert.Equal(["Bruno", "Carla", "anna"], Strings(lb.GetProperty("month"), "name"));      // a parità, per nome
        Assert.Equal([2, 2, 1], lb.GetProperty("month").EnumerateArray().Select(e => e.GetProperty("approved").GetInt32()));
        Assert.Equal(["anna", "Bruno", "Carla"], Strings(lb.GetProperty("all"), "name"));
        Assert.Equal(4, lb.GetProperty("all")[0].GetProperty("approved").GetInt32());

        _clock.Now = new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);       // a gennaio il mese riparte
        lb = (await Home()).Json.GetProperty("leaderboard");
        Assert.Empty(lb.GetProperty("month").EnumerateArray());
        Assert.Equal(3, lb.GetProperty("all").GetArrayLength());
    }

    [Fact]
    public async Task Classifica_al_massimo_dieci()
    {
        for (var i = 0; i < 12; i++) Form(Unit($"p{i}"), $"f{i}", author: User($"Persona{i:00}"));
        var all = (await Home()).Json.GetProperty("leaderboard").GetProperty("all");
        Assert.Equal(10, all.GetArrayLength());
        Assert.Equal("Persona00", all[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task In_evidenza_la_stessa_per_tutto_il_giorno_e_cambia_col_giorno()
    {
        var a = User("Anna");
        Form(Unit("alfa", "nome m"), "alfa-sdc", author: a, place: "Sorso");
        Form(Unit("alfa2", "nome m"), "alfa2-sdc", author: a);
        Unit("senza-forme");

        _clock.Now = new DateTimeOffset(2026, 12, 15, 0, 0, 1, TimeSpan.Zero);
        var mattina = (await Home()).Json.GetProperty("featured").GetProperty("italian").GetString();
        _clock.Now = new DateTimeOffset(2026, 12, 15, 23, 59, 59, TimeSpan.Zero);
        Assert.Equal(mattina, (await Home()).Json.GetProperty("featured").GetProperty("italian").GetString());
        _clock.Now = new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
        var domani = (await Home()).Json.GetProperty("featured");
        Assert.NotEqual(mattina, domani.GetProperty("italian").GetString());
        Assert.NotEqual("senza-forme", domani.GetProperty("italian").GetString());
        Assert.Equal("nome m", domani.GetProperty("category").GetString());
    }

    [Fact]
    public async Task In_evidenza_porta_tutte_le_forme_approvate_con_lingua_e_luogo()
    {
        var u = Unit("casa", "nome f");
        Form(u, "casa", place: "Sorso", decided: Now.AddHours(-3));
        Form(u, "domu", language: "src", decided: Now.AddHours(-2));
        Form(u, "cà", decided: Now.AddHours(-1));
        Form(u, "nascosta", ProposalStatus.Pending);

        var f = (await Home()).Json.GetProperty("featured");
        var forms = f.GetProperty("forms");
        Assert.Equal(["casa", "cà", "domu"], Strings(forms, "text"));
        Assert.Equal("Sassarese", forms[0].GetProperty("languageName").GetString());
        Assert.Equal("Sorso", forms[0].GetProperty("place").GetString());
        Assert.Equal(JsonValueKind.Null, forms[1].GetProperty("place").ValueKind);
        Assert.Equal("src", forms[2].GetProperty("language").GetString());
        Assert.Equal("Logudorese", forms[2].GetProperty("languageName").GetString());
    }

    [Fact]
    public async Task Ultime_otto_approvate_dell_archivio_dalla_piu_recente()
    {
        for (var i = 0; i < 10; i++) Form(Unit($"u{i}"), $"f{i}", decided: Now.AddMinutes(-100 + i));
        Form(Unit("Frase", "", Macondo), "di-macondo", decided: Now, variant: false);

        var latest = (await Home()).Json.GetProperty("latest");
        Assert.Equal(["f9", "f8", "f7", "f6", "f5", "f4", "f3", "f2"], Strings(latest, "text"));
        Assert.Equal("u9", latest[0].GetProperty("italian").GetString());
        Assert.Equal("Sassarese", latest[0].GetProperty("languageName").GetString());
        Assert.Equal(Now.AddMinutes(-91), latest[0].GetProperty("approvedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Avanzamento_di_Macondo_per_la_prima_lingua_aperta()
    {
        var a = Unit("Uno", "", Macondo);
        var b = Unit("Due", "", Macondo);
        Unit("Tre", "", Macondo);
        Unit("Spenta", "", Macondo, active: false);
        Form(a, "Unu", variant: false);
        Form(b, "Dui", ProposalStatus.Pending, variant: false);
        Form(b, "Dui-src", language: "src", variant: false);

        var m = (await Home()).Json.GetProperty("macondo");
        Assert.Equal("sdc", m.GetProperty("language").GetString());
        Assert.Equal("Sassarese", m.GetProperty("languageName").GetString());
        Assert.Equal(1, m.GetProperty("approved").GetInt32());
        Assert.Equal(3, m.GetProperty("total").GetInt32());

        await using (var db = _pg.NewDb())
            await db.Database.ExecuteSqlRawAsync("""UPDATE limbas.languages SET "OpenForProposals" = ("Code" IN ('src','sdn'))""");
        m = (await Home()).Json.GetProperty("macondo");
        Assert.Equal("sdn", m.GetProperty("language").GetString());       // in ordine di codice: sdn prima di src
        Assert.Equal(0, m.GetProperty("approved").GetInt32());

        await using (var db = _pg.NewDb())
            await db.Database.ExecuteSqlRawAsync("""UPDATE limbas.languages SET "OpenForProposals" = false""");
        Assert.Equal(JsonValueKind.Null, (await Home()).Json.GetProperty("macondo").ValueKind);
    }

    // ---- ricerca --------------------------------------------------------------------------

    [Theory]
    [InlineData("/v1/search")]
    [InlineData("/v1/search?q=")]
    [InlineData("/v1/search?q=%20a%20")]
    [InlineData("/v1/search?letter=1")]
    [InlineData("/v1/search?letter=ab")]
    [InlineData("/v1/search?letter=%C3%A8")]
    [InlineData("/v1/search?q=a&letter=b")]
    public async Task Ricerca_senza_criterio_valido_400(string url)
    {
        var (res, json, _) = await Get(url);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("invalid_query", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Ricerca_troppo_lunga_400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Get("/v1/search?q=" + new string('a', 61))).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get("/v1/search?q=" + new string('a', 60))).Res.StatusCode);
    }

    [Fact]
    public async Task Ricerca_senza_maiuscole_ne_accenti_prima_chi_inizia()
    {
        Unit("perché", "congiunzione");
        Form(Unit("essere"), "èssere");
        Unit("interessere");                                  // contiene «esse»
        Unit("città", "nome f");
        Form(Unit("casa", "nome f"), "Èssa");                 // la forma inizia con «essa»
        Unit("spenta-esse", active: false);

        var (res, json, _) = await Get("/v1/search?q=PERCHE");
        Assert.Equal("public, max-age=60", res.Headers.CacheControl!.ToString());
        Assert.Equal(["perché"], Strings(json.GetProperty("results"), "italian"));
        Assert.Equal("congiunzione", json.GetProperty("results")[0].GetProperty("category").GetString());

        json = (await Get("/v1/search?q=citta")).Json;
        Assert.Equal(["città"], Strings(json.GetProperty("results"), "italian"));

        json = (await Get("/v1/search?q=%20Ess%20")).Json;       // trim
        Assert.Equal(["casa", "essere", "interessere"], Strings(json.GetProperty("results"), "italian"));
        Assert.Equal(3, json.GetProperty("total").GetInt32());
        Assert.Equal(["Èssa"], Strings(json.GetProperty("results")[0].GetProperty("forms"), "text"));
        Assert.Empty(json.GetProperty("results")[2].GetProperty("forms").EnumerateArray());   // non ancora tradotta
    }

    [Fact]
    public async Task Ricerca_nelle_forme_approvate_e_caratteri_jolly_letterali()
    {
        Form(Unit("bambino", "nome m"), "pizzinnu");
        Form(Unit("ragazzo", "nome m"), "pizzoccu", ProposalStatus.Pending);
        Unit("100%_vero");
        Unit("cento");

        var json = (await Get("/v1/search?q=pizz")).Json;
        Assert.Equal(["bambino"], Strings(json.GetProperty("results"), "italian"));

        json = (await Get("/v1/search?q=%25_")).Json;
        Assert.Equal(["100%_vero"], Strings(json.GetProperty("results"), "italian"));
    }

    [Fact]
    public async Task Ricerca_al_massimo_venti_con_il_totale()
    {
        for (var i = 0; i < 25; i++) Unit($"parola{i:00}");
        var json = (await Get("/v1/search?q=parola")).Json;
        Assert.Equal(20, json.GetProperty("results").GetArrayLength());
        Assert.Equal(25, json.GetProperty("total").GetInt32());
        Assert.Equal("parola00", json.GetProperty("results")[0].GetProperty("italian").GetString());
    }

    [Fact]
    public async Task Per_lettera_solo_le_tradotte_in_ordine_alfabetico_senza_accenti()
    {
        Form(Unit("estate", "nome f"), "istiu");
        Form(Unit("èra", "nome f"), "era");
        Form(Unit("Elmo", "nome m"), "elmu");
        Unit("esca", "nome f");                                          // senza forme approvate
        Form(Unit("entrare"), "intrà", ProposalStatus.Pending);
        Form(Unit("erba", "nome f", active: false), "erba");
        Form(Unit("acqua", "nome f"), "eba");                            // la forma inizia per E, l'italiano no

        var (res, json, _) = await Get("/v1/search?letter=e");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(["Elmo", "èra", "estate"], Strings(json.GetProperty("results"), "italian"));
        Assert.Equal(3, json.GetProperty("total").GetInt32());
        Assert.Equal(["Elmo", "èra", "estate"], Strings((await Get("/v1/search?letter=E")).Json.GetProperty("results"), "italian"));
    }
}
