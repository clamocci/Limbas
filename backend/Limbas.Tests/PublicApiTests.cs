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
        _factory = NewFactory(cacheSeconds: 0);     // i test cambiano i dati fra due chiamate: la cache la prova un test a parte
        using var db = pg.NewDb();
        db.Database.ExecuteSqlRaw("""
            TRUNCATE limbas.supports, limbas.skips, limbas.proposal_events, limbas.proposals, limbas.unit_keys, limbas.units,
                     limbas.sessions, limbas.login_tokens, limbas.curators, limbas.external_logins, limbas.users CASCADE;
            UPDATE limbas.languages SET "OpenForProposals" = ("Code" = 'sdc');
            """);
    }

    public void Dispose() => _factory.Dispose();

    private WebApplicationFactory<Program> NewFactory(int cacheSeconds) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString,
                ["Web:BaseUrl"] = "http://limbas.localhost",
                ["RateLimits:PublicPerMinute"] = "10000",
                ["Public:CacheSeconds"] = cacheSeconds.ToString(),
            }));
            b.ConfigureServices(s => s.AddSingleton<TimeProvider>(_clock));
        });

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
        DateTimeOffset? decided = null, string language = "sdc", string? place = null, bool nameHidden = false, bool variant = true,
        Guid? original = null)
    {
        using var db = _pg.NewDb();
        var p = new Proposal
        {
            Id = Guid.NewGuid(), UnitId = unit, LanguageCode = language, Text = text, AuthorId = author,
            Origin = author is null ? ProposalOrigin.Import : ProposalOrigin.User, Status = status,
            CreatedAt = Now.AddDays(-40), DecidedAt = status == ProposalStatus.Pending ? null : decided ?? Now.AddHours(-1),
            Place = place, AuthorNameHidden = nameHidden, IsVariant = variant, OriginalProposalId = original,
        };
        db.Proposals.Add(p);
        db.SaveChanges();
        return p.Id;
    }

    private Task<(HttpResponseMessage Res, JsonElement Json, string Raw)> Get(string url) => Get(_factory, url);

    private static async Task<(HttpResponseMessage Res, JsonElement Json, string Raw)> Get(WebApplicationFactory<Program> factory, string url)
    {
        var res = await factory.CreateClient().GetAsync(url);
        var raw = await res.Content.ReadAsStringAsync();
        return (res, JsonDocument.Parse(raw).RootElement.Clone(), raw);
    }

    private Task<(HttpResponseMessage Res, JsonElement Json, string Raw)> Home() => Get("/v1/home");

    private static string[] Strings(JsonElement arr, string prop) => arr.EnumerateArray().Select(e => e.GetProperty(prop).GetString()!).ToArray();

    // ---- home -----------------------------------------------------------------------------

    [Fact]
    public async Task Parola_con_piu_significati_porta_id_ed_esempio_d_uso_e_con_uno_solo_nessun_esempio()
    {
        var det = Unit("questo", "determinante");
        var pro = Unit("questo", "pronome");
        var solo = Unit("cavallo", "nome m");

        var (res, json, _) = await Get("/v1/word?it=questo");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var due = json.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal([det, pro], due.Select(r => r.GetProperty("unitId").GetGuid()));
        Assert.Equal("*questo* libro è mio", due[0].GetProperty("example").GetString());
        Assert.Equal("preferisco *questo*", due[1].GetProperty("example").GetString());

        var uno = (await Get("/v1/word?it=cavallo")).Json.GetProperty("results")[0];
        Assert.Equal(solo, uno.GetProperty("unitId").GetGuid());
        Assert.Equal(JsonValueKind.Null, uno.GetProperty("example").ValueKind);
    }

    [Fact]
    public async Task Le_lingue_e_i_comuni_sono_pubblici()
    {
        var lingue = (await Get("/v1/languages")).Json.EnumerateArray().ToList();
        Assert.Equal(7, lingue.Count);
        var comuni = (await Get("/v1/comuni")).Json.EnumerateArray().ToList();
        Assert.Equal(377, comuni.Count);
        var sorso = comuni.Single(c => c.GetProperty("name").GetString() == "Sorso");
        Assert.Equal("sdc", sorso.GetProperty("language").GetString());
        // Ogni comune ha la sua lingua, anche uno che la mappa della home non nomina.
        Assert.Equal("nuorese", comuni.Single(c => c.GetProperty("name").GetString() == "Bitti").GetProperty("language").GetString());
        Assert.All(comuni, c => Assert.Equal(JsonValueKind.String, c.GetProperty("language").ValueKind));
    }

    [Fact]
    public async Task I_comuni_hanno_il_punto_del_centro_abitato()
    {
        var comuni = (await Get("/v1/comuni")).Json.EnumerateArray().ToList();
        // Tutti dentro il riquadro della Sardegna, nessuno a zero.
        Assert.All(comuni, c =>
        {
            Assert.InRange(c.GetProperty("lat").GetDouble(), 38.8, 41.3);
            Assert.InRange(c.GetProperty("lon").GetDouble(), 8.1, 9.9);
        });
        // La città di Sassari, non il centro del suo territorio (che finirebbe nella Nurra).
        var sassari = comuni.Single(c => c.GetProperty("name").GetString() == "Sassari");
        Assert.Equal(40.73, sassari.GetProperty("lat").GetDouble(), 0.02);
        Assert.Equal(8.56, sassari.GetProperty("lon").GetDouble(), 0.04);
    }

    [Fact]
    public async Task Archivio_solo_parole_attive_con_forme_approvate_senza_nomi_ne_id()
    {
        var a = User("Anna");
        var cavallo = Unit("e2e-cavallo", "nome m");
        Form(cavallo, "[ESEMPIO] uno", author: a, place: "sorso");
        Form(cavallo, "[ESEMPIO] due", language: "sro", place: "un posto che non c'è");
        Form(cavallo, "[ESEMPIO] attesa", ProposalStatus.Pending, a);
        Form(cavallo, "[ESEMPIO] rifiutata", ProposalStatus.Rejected, a);
        Unit("senza-forme");
        Form(Unit("spenta", active: false), "[ESEMPIO] spenta");
        Form(Unit("di-macondo", project: Macondo), "[ESEMPIO] macondo");

        var (res, json, raw) = await Get("/v1/archive");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("public, max-age=60", res.Headers.CacheControl!.ToString());
        var parola = Assert.Single(json.GetProperty("words").EnumerateArray().ToList());
        Assert.Equal("e2e-cavallo", parola.GetProperty("italian").GetString());
        Assert.Equal("nome m", parola.GetProperty("category").GetString());
        var forme = parola.GetProperty("forms").EnumerateArray().ToList();
        Assert.Equal(["[ESEMPIO] uno", "[ESEMPIO] due"], forme.Select(f => f.GetProperty("text").GetString()));
        Assert.Equal(["sdc", "sro"], forme.Select(f => f.GetProperty("language").GetString()));
        Assert.Equal(["Sorso", "un posto che non c'è"], forme.Select(f => f.GetProperty("place").GetString()));
        Assert.Equal([false, true], forme.Select(f => f.GetProperty("imported").GetBoolean()));
        Assert.DoesNotContain("Anna", raw);
        Assert.DoesNotContain(cavallo.ToString(), raw);
    }

    [Fact]
    public async Task La_home_di_macondo_resta_in_sassarese_anche_con_le_lingue_dell_archivio()
    {
        Unit("Ciao", "", Macondo);
        var m = (await Home()).Json.GetProperty("macondo");
        Assert.Equal("sdc", m.GetProperty("language").GetString());
    }

    [Fact]
    public async Task Parola_tutte_le_categorie_e_solo_le_forme_approvate()
    {
        var nome = Unit("porta", "nome f");
        Unit("porta", "verbo");
        Unit("porta", "avverbio", active: false);
        Unit("porta", "altro", project: Macondo);
        Form(nome, "[ESEMPIO] approvata");
        Form(nome, "[ESEMPIO] attesa", ProposalStatus.Pending);

        var (res, json, raw) = await Get("/v1/word?it=porta");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var results = json.GetProperty("results");
        Assert.Equal(["nome f", "verbo"], Strings(results, "category"));
        Assert.Equal(["[ESEMPIO] approvata"], Strings(results[0].GetProperty("forms"), "text"));
        Assert.Empty(results[1].GetProperty("forms").EnumerateArray());
        Assert.DoesNotContain("attesa", raw);

        Assert.Equal(HttpStatusCode.NotFound, (await Get("/v1/word?it=inesistente")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Get("/v1/word?it=")).Res.StatusCode);
    }

    [Fact]
    public async Task Parola_il_nome_di_chi_ha_scritto_esce_solo_se_si_puo_mostrare()
    {
        var unit = Unit("e2e-nomi", "nome m");
        var anna = User("Anna");
        var originale = Form(unit, "[ESEMPIO] originale", ProposalStatus.Superseded, anna);
        Form(unit, "[ESEMPIO] a", author: anna, decided: Now.AddHours(-6));
        Form(unit, "[ESEMPIO] b nome tolto", author: anna, nameHidden: true, decided: Now.AddHours(-5));
        Form(unit, "[ESEMPIO] c non vuole", author: User("Segreta", showName: false), decided: Now.AddHours(-4));
        Form(unit, "[ESEMPIO] d sospesa", author: User("Sospesa", suspended: true), decided: Now.AddHours(-3));
        Form(unit, "[ESEMPIO] e corretta", author: User("Curatore"), original: originale, decided: Now.AddHours(-2));
        Form(unit, "[ESEMPIO] f importata", decided: Now.AddHours(-1));

        var forme = (await Get("/v1/word?it=e2e-nomi")).Json.GetProperty("results")[0].GetProperty("forms");
        Assert.Equal(["Anna", null, null, null, "Anna", null],
            forme.EnumerateArray().Select(f => f.GetProperty("author").GetString()));
    }

    [Fact]
    public async Task Home_anonima_con_cache_pubblica_di_60_secondi()
    {
        var (res, json, _) = await Home();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("public, max-age=60", res.Headers.CacheControl!.ToString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("featured").ValueKind);
        Assert.False(json.TryGetProperty("counts", out _));       // la pagina non li usa: non escono
        Assert.Empty(json.GetProperty("latest").EnumerateArray());
        Assert.Empty(json.GetProperty("heard").EnumerateArray());       // voci pubblicate: spente di default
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
    public async Task Correzione_del_curatore_conta_per_l_autore_dell_originale()
    {
        var autrice = User("Autrice");
        var curatore = User("Curatore");
        var nascosta = User("Riservata");
        var sospesa = User("Sospesa", suspended: true);
        var monthStart = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        // Originale dell'autrice superato dalla correzione del curatore, approvata a dicembre.
        var u1 = Unit("uno");
        var o1 = Form(u1, "unu-scritta-male", ProposalStatus.Superseded, autrice, decided: monthStart.AddDays(-20));
        Form(u1, "unu", author: curatore, decided: monthStart.AddDays(2), original: o1);
        // Originale con il nome nascosto: la correzione non lo fa comparire, né compare il curatore.
        var u2 = Unit("due");
        var o2 = Form(u2, "dui-x", ProposalStatus.Superseded, nascosta, nameHidden: true);
        Form(u2, "dui", author: curatore, original: o2);
        // Autrice sospesa: la correzione non conta per nessuno.
        var u3 = Unit("tre");
        var o3 = Form(u3, "tre-x", ProposalStatus.Superseded, sospesa);
        Form(u3, "tre", author: curatore, original: o3);
        // Originale importato, senza autore: nessuno in classifica.
        var u4 = Unit("quattro");
        var o4 = Form(u4, "battoru-x", ProposalStatus.Superseded);
        Form(u4, "battoru", author: curatore, original: o4);

        var (_, json, raw) = await Home();
        var lb = json.GetProperty("leaderboard");
        Assert.Equal(["Autrice"], Strings(lb.GetProperty("all"), "name"));
        Assert.Equal(1, lb.GetProperty("all")[0].GetProperty("approved").GetInt32());
        Assert.Equal(["Autrice"], Strings(lb.GetProperty("month"), "name"));     // il mese è quello dell'approvazione della correzione
        Assert.DoesNotContain("Curatore", raw);
        Assert.DoesNotContain("Riservata", raw);
        Assert.DoesNotContain("Sospesa", raw);
    }

    [Fact]
    public async Task Classifica_porta_la_lingua_prevalente_del_periodo()
    {
        var anna = User("Anna");
        var monthStart = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        // Di sempre: 3 in logudorese (novembre), 2 in sassarese (dicembre). Nel mese: solo sassarese.
        for (var i = 0; i < 3; i++) Form(Unit($"nov{i}"), $"n{i}", author: anna, language: "src", decided: monthStart.AddDays(-3));
        for (var i = 0; i < 2; i++) Form(Unit($"dic{i}"), $"d{i}", author: anna, decided: monthStart.AddDays(2));
        // A parità vince il codice minore.
        var bea = User("Bea");
        Form(Unit("b1"), "b1", author: bea, language: "src");
        Form(Unit("b2"), "b2", author: bea, language: "sdc");

        var lb = (await Home()).Json.GetProperty("leaderboard");
        var all = lb.GetProperty("all");
        Assert.Equal("Anna", all[0].GetProperty("name").GetString());
        Assert.Equal(5, all[0].GetProperty("approved").GetInt32());
        Assert.Equal("src", all[0].GetProperty("language").GetString());
        Assert.Equal("Sardo logudorese", all[0].GetProperty("languageName").GetString());
        var anMese = lb.GetProperty("month").EnumerateArray().Single(e => e.GetProperty("name").GetString() == "Anna");
        Assert.Equal("sdc", anMese.GetProperty("language").GetString());
        Assert.Equal("Sassarese", anMese.GetProperty("languageName").GetString());
        var b = all.EnumerateArray().Single(e => e.GetProperty("name").GetString() == "Bea");
        Assert.Equal("sdc", b.GetProperty("language").GetString());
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
        for (var i = 0; i < 6; i++) Form(Unit($"alfa{i}", "nome m"), $"alfa{i}-sdc", author: a, place: "Sorso");
        Unit("senza-forme");
        Form(Unit("solo-in-attesa"), "attesa", ProposalStatus.Pending, a);
        Form(Unit("spenta", active: false), "spenta-sdc", author: a);

        async Task<string> Pick(DateTimeOffset at)
        {
            _clock.Now = at;
            return (await Home()).Json.GetProperty("featured").GetProperty("italian").GetString()!;
        }

        var giorno = new DateTimeOffset(2026, 12, 15, 0, 0, 1, TimeSpan.Zero);
        var mattina = await Pick(giorno);
        Assert.Equal(mattina, await Pick(giorno.AddHours(12)));
        Assert.Equal(mattina, await Pick(new DateTimeOffset(2026, 12, 15, 23, 59, 59, TimeSpan.Zero)));

        // Su due settimane la scelta cambia (md5 di giorno e id) e resta fra le parole con forme approvate.
        var scelte = new List<string>();
        for (var d = 0; d < 14; d++) scelte.Add(await Pick(giorno.AddDays(d)));
        Assert.True(scelte.Distinct().Count() > 1);
        Assert.All(scelte, x => Assert.StartsWith("alfa", x));
        Assert.Equal("nome m", (await Home()).Json.GetProperty("featured").GetProperty("category").GetString());
    }

    [Fact]
    public async Task Home_e_ricerca_in_cache_sul_server_per_sessanta_secondi()
    {
        using var cached = NewFactory(cacheSeconds: 60);
        Form(Unit("prima"), "prima-sdc", author: User("Anna"));
        var home1 = (await Get(cached, "/v1/home")).Raw;
        Assert.Equal(1, (await Get(cached, "/v1/search?q=prima")).Json.GetProperty("total").GetInt32());

        Form(Unit("seconda"), "seconda-sdc", author: User("Bruno"));
        Assert.Equal(home1, (await Get(cached, "/v1/home")).Raw);                                   // stessa risposta, dalla memoria
        Assert.Equal(0, (await Get(cached, "/v1/search?q=seconda")).Json.GetProperty("total").GetInt32());
        Assert.Contains("seconda-sdc", (await Get(_factory, "/v1/home")).Raw);                      // senza cache, il dato c'è

        _clock.Now = _clock.Now.AddDays(1);                                                          // un giorno nuovo è un'altra chiave
        Assert.Contains("seconda-sdc", (await Get(cached, "/v1/home")).Raw);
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
        Assert.Equal("Sardo logudorese", forms[2].GetProperty("languageName").GetString());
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

    [Theory]
    [InlineData("Perché", "perche")]
    [InlineData("CITTÀ", "citta")]
    [InlineData("àèéìòù", "aeeiou")]
    [InlineData("niño", "nino")]
    [InlineData("100%_vero", "100%_vero")]
    public void Normalizzazione_minuscole_senza_accenti(string text, string folded) =>
        Assert.Equal(folded, Limbas.Api.Endpoints.PublicEndpoints.Fold(text));

    [Fact]
    public async Task Ricerca_conta_e_pagina_dallo_stesso_risultato()
    {
        for (var i = 0; i < 22; i++) Unit($"cerca{i:00}");
        Form(Unit("zeta"), "cercata");                          // trovata per la forma: tradotta e inizia con «cerca», quindi prima delle non tradotte
        var json = (await Get("/v1/search?q=cerca")).Json;
        Assert.Equal(23, json.GetProperty("total").GetInt32());
        var results = Strings(json.GetProperty("results"), "italian");
        Assert.Equal(20, results.Length);
        Assert.Equal("zeta", results[0]);                         // tradotta prima delle altre
        Assert.Equal("cerca00", results[1]);                      // poi in ordine alfabetico
        Assert.Contains("zeta", (await Get("/v1/search?q=ercat")).Raw);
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
