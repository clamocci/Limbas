// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Api.Endpoints;
using Limbas.Api.Metrics;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>
/// Le statistiche di visite e ricerche. Come nei «Numeri», ogni test ha il suo anno (orologio fisso): il database è condiviso e i totali sono globali.
/// </summary>
[Collection("pg")]
public class MetricheTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private const string Firefox = "Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0";
    private const string Iphone = "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Mobile/15E148";
    private const string Ip = "203.0.113.77";
    private static int _year = 2100;
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly FixedClock _clock;
    private readonly List<WebApplicationFactory<Program>> _factories = [];
    private readonly List<Guid> _units = [];
    private readonly List<Guid> _users = [];

    public MetricheTests(PostgresFixture pg)
    {
        _pg = pg;
        _clock = new FixedClock(new DateTimeOffset(Interlocked.Increment(ref _year), 6, 15, 10, 0, 0, TimeSpan.Zero));
    }

    public void Dispose()
    {
        foreach (var f in _factories) f.Dispose();
        using var db = _pg.NewDb();
        var proposals = db.Proposals.Where(p => _units.Contains(p.UnitId)).Select(p => p.Id);
        db.Recordings.Where(r => proposals.Contains(r.ProposalId)).ExecuteDelete();
        db.Proposals.Where(p => _units.Contains(p.UnitId)).ExecuteDelete();
        db.Units.Where(u => _units.Contains(u.Id)).ExecuteDelete();
        db.Sessions.Where(x => _users.Contains(x.UserId)).ExecuteDelete();
        db.LoginTokens.Where(x => _users.Contains(x.UserId)).ExecuteDelete();
        db.Users.Where(u => _users.Contains(u.Id)).ExecuteDelete();
    }

    // ---- aiuti ----------------------------------------------------------------------------

    private DateOnly Today => DateOnly.FromDateTime(_clock.Now.UtcDateTime);
    private string Window => $"from={Today.AddDays(-6):yyyy-MM-dd}&to={Today.AddDays(2):yyyy-MM-dd}";

    private WebApplicationFactory<Program> Factory(params (string Key, string Value)[] extra)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
            ["RateLimits:MetricsPerMinute"] = "100000", ["RateLimits:PublicPerMinute"] = "100000", ["Metrics:FlushSeconds"] = "3600", ["Public:CacheSeconds"] = "0",
        };
        foreach (var (key, value) in extra) settings[key] = value;
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings));
            b.ConfigureServices(s => { s.AddSingleton<TimeProvider>(_clock); s.AddSingleton<Limbas.Application.IEmailSender>(_mail); });
        });
        _factories.Add(factory);
        return factory;
    }

    private static async Task<HttpResponseMessage> Send(HttpClient c, string url, string? agent = Firefox, string ip = Ip)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (agent is not null) req.Headers.TryAddWithoutValidation("User-Agent", agent);
        req.Headers.TryAddWithoutValidation("Accept-Language", "it-IT,it;q=0.9");
        req.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
        return await c.SendAsync(req);
    }

    private static async Task Signal(HttpClient c, string query, string? agent = Firefox, string ip = Ip)
    {
        var r = await Send(c, "/v1/m?" + query, agent, ip);
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.False(r.Headers.Contains("Set-Cookie"));
        Assert.True(r.Headers.CacheControl!.NoStore);
    }

    private async Task Flush(WebApplicationFactory<Program> factory)
    {
        await using var db = _pg.NewDb();
        await factory.Services.GetRequiredService<MetricsRecorder>().FlushAsync(db);
    }

    private async Task<List<MetricDaily>> Rows(string metric)
    {
        await using var db = _pg.NewDb();
        var day = Today;
        return await db.MetricDaily.AsNoTracking().Where(m => m.Day == day && m.Metric == metric).ToListAsync();
    }

    private async Task<int> Count(string metric, string dim1 = "", string? dim2 = null) =>
        (await Rows(metric)).Where(r => r.Dim1 == dim1 && (dim2 is null || r.Dim2 == dim2)).Sum(r => r.Count);

    private async Task<MetricDailyVisitors?> Visitors()
    {
        await using var db = _pg.NewDb();
        var day = Today;
        return await db.MetricDailyVisitors.AsNoTracking().SingleOrDefaultAsync(v => v.Day == day);
    }

    private async Task<string> Word()
    {
        var text = "zz" + new string(Guid.NewGuid().ToString("N").Where(char.IsLetter).Take(8).ToArray()) + "q";
        var id = Guid.NewGuid();
        _units.Add(id);
        await using var db = _pg.NewDb();
        db.Units.Add(new Unit { Id = id, ProjectId = PublicEndpoints.ArchiveId, Text = text, Context = "nome", Section = "Nomi", Priority = 1, Active = true });
        await db.SaveChangesAsync();
        return text;
    }

    private async Task<HttpClient> SignIn(WebApplicationFactory<Program> factory, bool admin)
    {
        var email = $"m.{Guid.NewGuid():N}@esempio.it";
        var c = factory.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        await Accesso.EntraAsync(c, _mail, email);
        await using var db = _pg.NewDb();
        _users.Add(await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync());
        if (admin) await db.Users.Where(u => u.NormalizedEmail == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        return c;
    }

    private static async Task<JsonElement> Json(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    // ---- il segnale -----------------------------------------------------------------------

    [Fact]
    public async Task IlSegnaleContaSoloValoriDiElenchiChiusiENonTieneIndirizzoNeBrowser()
    {
        var f = Factory();
        var c = f.CreateClient();
        await Signal(c, "e=visita&p=home&r=www.google.com");
        await Signal(c, "e=visita&p=pagina-segreta-123&r=sito.esempio.it&da=whatsapp", Iphone);
        await Signal(c, "e=visita&p=home&r=interno&da=sconosciuta-mia");
        await Signal(c, "e=visita&p=home", "Googlebot/2.1");
        await Signal(c, "e=visita&p=home", agent: null);
        await Signal(c, "e=condividi&tipo=immagine");
        await Signal(c, "e=condividi&tipo=altro-valore");
        await Signal(c, "e=modulo_aperto&tipo=parola");
        await Signal(c, "e=filtro&dove=atlante&tipo=lingua&v=sdc");
        await Signal(c, "e=filtro&dove=atlante&tipo=lingua&v=inventata");
        await Signal(c, "e=niente&x=1");
        await Signal(c, "");
        await Flush(f);

        Assert.Equal(2, await Count("visita", "home"));
        Assert.Equal(1, await Count("visita", "altro"));
        Assert.Equal(1, await Count("provenienza", "ricerca"));
        Assert.Equal(2, await Count("provenienza", "campagna"));
        Assert.Equal(1, await Count("campagna", "whatsapp"));
        Assert.Equal(1, await Count("campagna", "altra"));
        Assert.Equal(1, await Count("dispositivo", "telefono"));
        Assert.Equal(2, await Count("dispositivo", "computer"));
        Assert.Equal(3, await Count("lingua_browser", "it"));
        Assert.Equal(["immagine"], (await Rows("condividi")).Select(r => r.Dim1).ToArray());
        Assert.Equal(1, await Count("modulo_aperto", "parola"));
        Assert.Equal(1, await Count("filtro_lingua", "sdc", "atlante"));
        Assert.Single(await Rows("filtro_lingua"));
        Assert.Equal(2, (await Visitors())!.Visitors);

        await using var db = _pg.NewDb();
        var day = Today;
        var everything = JsonSerializer.Serialize(new
        {
            a = await db.MetricDaily.Where(m => m.Day == day).ToListAsync(),
            b = await db.MetricDailyVisitors.Where(m => m.Day == day).ToListAsync(),
            c = await db.SearchDaily.Where(m => m.Day == day).ToListAsync(),
        });
        foreach (var secret in new[] { Ip, "Mozilla", "Firefox", "iPhone OS", "google", "sito.esempio.it", "sconosciuta-mia", "pagina-segreta" })
            Assert.DoesNotContain(secret, everything, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task IVisitatoriSiContanoUnaVoltaAlGiornoELaScritturaNonRaddoppia()
    {
        var f = Factory();
        var c = f.CreateClient();
        await Signal(c, "e=visita&p=home");
        await Signal(c, "e=visita&p=parole");
        await Flush(f);
        await Flush(f);
        Assert.Equal(1, (await Visitors())!.Visitors);
        Assert.Equal(1, await Count("visita", "home"));

        await Signal(c, "e=visita&p=home", ip: "198.51.100.9");
        await Signal(c, "e=visita&p=home");
        await Flush(f);
        var v = (await Visitors())!;
        Assert.Equal((2, false), (v.Visitors, v.Restarted));
        Assert.Equal(3, await Count("visita", "home"));

        // Il server riparte nello stesso giorno: si riparte dal numero scritto, e si dice.
        var again = Factory();
        await Signal(again.CreateClient(), "e=visita&p=home");
        await Flush(again);
        v = (await Visitors())!;
        Assert.Equal((3, true), (v.Visitors, v.Restarted));

        // Il giorno dopo la stessa persona conta di nuovo.
        _clock.Now = _clock.Now.AddDays(1);
        await Signal(c, "e=visita&p=home");
        await Flush(f);
        Assert.Equal(1, (await Visitors())!.Visitors);
    }

    [Fact]
    public async Task OltreIlLimiteIlSegnaleRisponde204ENonConta()
    {
        var f = Factory(("RateLimits:MetricsPerMinute", "1"));
        var c = f.CreateClient();
        await Signal(c, "e=visita&p=home");
        await Signal(c, "e=visita&p=home");
        await Flush(f);
        Assert.Equal(1, await Count("visita", "home"));
        Assert.Equal(1, await Count("429", "metrics"));
    }

    [Fact]
    public async Task SpentoNonContaENonScriveEIlResocontoLoDice()
    {
        var f = Factory(("Metrics:Enabled", "false"));
        var c = f.CreateClient();
        await Signal(c, "e=visita&p=home");
        await Signal(c, "e=ricerca&dove=home&q=gatto");
        await Flush(f);
        await using var db = _pg.NewDb();
        var day = Today;
        Assert.False(await db.MetricDaily.AnyAsync(m => m.Day == day));
        Assert.False(await db.MetricDailyVisitors.AnyAsync(m => m.Day == day));
        Assert.False(await db.SearchDaily.AnyAsync(m => m.Day == day));
        var admin = await SignIn(f, admin: true);
        Assert.False((await Json(admin, "/v1/admin/metrics/visits?" + Window)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task UnaMisuraHaUnTettoDiValoriDiversiAlGiorno()
    {
        var recorder = new MetricsRecorder(_clock, new MetricsOptions(new ConfigurationBuilder().Build()));
        for (var i = 0; i < MetricsRecorder.MaxKeysPerMetric + 10; i++) recorder.Count("prova_tetto", "v" + i);
        await using var db = _pg.NewDb();
        await recorder.FlushAsync(db);
        var rows = await Rows("prova_tetto");
        Assert.Equal(MetricsRecorder.MaxKeysPerMetric + 1, rows.Count);
        Assert.Equal(10, rows.Single(r => r.Dim1 == "altro").Count);
    }

    [Fact]
    public async Task LeImpronteInMemoriaHannoUnTettoSuTuttiITestiInsieme()
    {
        var recorder = new MetricsRecorder(_clock, new MetricsOptions(new ConfigurationBuilder().Build())) { MaxFingerprints = 3 };
        var tag = Guid.NewGuid().ToString("N")[..8];
        DefaultHttpContext From(string ip) => new() { Connection = { RemoteIpAddress = IPAddress.Parse(ip) } };
        for (var i = 1; i <= 5; i++)
        {
            recorder.Visitor(From("198.51.100." + i));
            recorder.Term(From("198.51.100." + i), "uno" + tag, false, "", false);
            recorder.Term(From("198.51.100." + i), "due" + tag, false, "", false);
        }
        await using var db = _pg.NewDb();
        await recorder.FlushAsync(db);
        var day = Today;
        var rows = await db.SearchDaily.AsNoTracking().Where(s => s.Day == day && s.Term.EndsWith(tag)).ToListAsync();
        Assert.Equal(10, rows.Sum(r => r.Count));
        Assert.Equal(3, rows.Sum(r => r.Visitors));
        Assert.Equal(3, (await Visitors())!.Visitors);

        // Il giorno dopo le impronte di ieri si buttano e il posto si libera.
        _clock.Now = _clock.Now.AddDays(1);
        await recorder.FlushAsync(db);
        recorder.Visitor(From("198.51.100.1"));
        await recorder.FlushAsync(db);
        Assert.Equal(1, (await Visitors())!.Visitors);
    }

    [Fact]
    public async Task LaStessaReteIPv6ELaStessaPersonaAncheConUnAltraLingua()
    {
        var f = Factory();
        var c = f.CreateClient();
        await Signal(c, "e=visita&p=home", ip: "2001:db8:1:2::1");
        await Signal(c, "e=visita&p=home", ip: "2001:db8:1:2:aaaa::2");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/v1/m?e=visita&p=home"))
        {
            req.Headers.TryAddWithoutValidation("User-Agent", Firefox);
            req.Headers.TryAddWithoutValidation("Accept-Language", "de-DE");
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", "2001:db8:1:2::1");
            await c.SendAsync(req);
        }
        await Flush(f);
        Assert.Equal(1, (await Visitors())!.Visitors);
    }

    // ---- ricerche e soglie ------------------------------------------------------------------

    [Fact]
    public async Task UnTestoCercatoEsceSoloSopraLaSogliaELoClassificaIlServer()
    {
        var f = Factory();
        var c = f.CreateClient();
        var word = await Word();
        var missing = "xx" + word;
        var rare = "yy" + word;
        foreach (var ip in new[] { "198.51.100.1", "198.51.100.2", "198.51.100.3" })
        {
            await Signal(c, "e=ricerca&dove=home&q=" + word.ToUpperInvariant(), ip: ip);
            await Signal(c, "e=ricerca&dove=archivio&q=" + missing, ip: ip);
        }
        // Due sole persone, anche se una insiste: non esce.
        for (var i = 0; i < 5; i++) await Signal(c, "e=ricerca&dove=home&q=" + rare);
        await Signal(c, "e=ricerca&dove=home&q=" + rare, ip: "198.51.100.1");
        await Signal(c, "e=ricerca&dove=home&q=" + Uri.EscapeDataString("qualcuno@esempio.it"));
        await Signal(c, "e=ricerca&dove=home&q=" + Uri.EscapeDataString("https://esempio.it/x"));
        await Signal(c, "e=ricerca&dove=altrove&q=" + word);
        await Flush(f);

        await using var db = _pg.NewDb();
        var day = Today;
        var stored = await db.SearchDaily.AsNoTracking().Where(s => s.Day == day).ToListAsync();
        Assert.Equal(new[] { rare, missing, word }.Order(), stored.Select(s => s.Term).Order());
        Assert.True(stored.Single(s => s.Term == word).Found);
        Assert.False(stored.Single(s => s.Term == missing).Found);

        var admin = await SignIn(f, admin: true);
        var r = await admin.GetAsync("/v1/admin/metrics/searches?" + Window);
        var raw = await r.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.DoesNotContain(rare, raw);
        Assert.DoesNotContain("esempio.it", raw);
        var json = JsonDocument.Parse(raw).RootElement;
        Assert.Equal(3, json.GetProperty("minVisitors").GetInt32());
        Assert.Equal(14, json.GetProperty("total").GetProperty("value").GetInt32());
        Assert.Equal(3, json.GetProperty("found").GetInt32());
        Assert.Equal(11, json.GetProperty("notFound").GetInt32());
        var notFound = Assert.Single(json.GetProperty("notFoundTerms").EnumerateArray().ToList());
        Assert.Equal((missing, 3, "archivio"), (notFound.GetProperty("term").GetString(), notFound.GetProperty("visitors").GetInt32(), notFound.GetProperty("mostlyFrom").GetString()));
        Assert.Equal(8, json.GetProperty("otherNotFoundSearches").GetInt32());
        Assert.Equal(word, Assert.Single(json.GetProperty("foundTerms").EnumerateArray().ToList()).GetProperty("term").GetString());

        var csv = await admin.GetStringAsync("/v1/admin/metrics.csv?" + Window);
        Assert.StartsWith("giorno,misura,dettaglio1,dettaglio2,conteggio\r\n", csv);
        Assert.DoesNotContain(word, csv);
        Assert.DoesNotContain(rare, csv);
    }

    // ---- i conteggi del server e le letture -------------------------------------------------

    [Fact]
    public async Task IlServerContaLeSchedeApertePerLePersoneEGliInvii()
    {
        var f = Factory();
        var c = f.CreateClient();
        var word = await Word();
        Assert.Equal(HttpStatusCode.OK, (await Send(c, "/v1/word?it=" + word)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(c, "/v1/word?it=" + word, "Googlebot/2.1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(c, "/v1/word?it=assente" + word)).StatusCode);
        c.DefaultRequestHeaders.Add("Origin", Origin);
        var sent = await c.PostAsJsonAsync("/v1/words", new { });
        Assert.False(sent.IsSuccessStatusCode);
        await Flush(f);

        Assert.Equal(1, await Count("scheda_parola", word, "it"));
        Assert.Equal(1, await Count("invio", "parola", ((int)sent.StatusCode).ToString()));
        Assert.Equal(3, (await Rows("api")).Where(r => r.Dim1 == "/v1/word").Sum(r => r.Count));
        Assert.DoesNotContain(await Rows("api"), r => r.Dim1.Contains(word) || r.Dim1 == "/v1/m");
    }

    [Fact]
    public async Task LeLettureSonoSoloPerChiAmministraEHannoIlLoroContratto()
    {
        var f = Factory();
        var urls = new[] { "visits", "searches", "consultation", "contributions", "technical" }.Select(n => "/v1/admin/metrics/" + n)
            .Append("/v1/admin/metrics.csv").ToArray();
        var anon = f.CreateClient();
        foreach (var url in urls) Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(url)).StatusCode);
        var plain = await SignIn(f, admin: false);
        foreach (var url in urls) Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync(url)).StatusCode);

        var word = await Word();
        var c = f.CreateClient();
        await Signal(c, "e=visita&p=parola&r=it.wikipedia.org");
        await Signal(c, "e=visita&p=atlante&r=interno");
        await Signal(c, "e=modulo_aperto&tipo=registrazione");
        await Signal(c, "e=modulo_aperto&tipo=frase");
        await Signal(c, "e=filtro&dove=atlante&tipo=lingua&v=sdc");
        Assert.Equal(HttpStatusCode.OK, (await Send(c, "/v1/word?it=" + word)).StatusCode);
        await Flush(f);
        await using (var db = _pg.NewDb())
        {
            var unit = await db.Units.Where(u => u.Text == word).Select(u => u.Id).SingleAsync();
            var proposal = new Proposal { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = "sdc", Text = "p" + word, Origin = ProposalOrigin.Import, Status = ProposalStatus.Approved, CreatedAt = _clock.Now };
            db.Proposals.Add(proposal);
            db.Recordings.Add(new Recording { Id = Guid.NewGuid(), ProposalId = proposal.Id, SubmittedProposalId = proposal.Id, Status = RecordingStatus.Approved, ConsentAt = _clock.Now, CreatedAt = _clock.Now, DecidedAt = _clock.Now });
            await db.SaveChangesAsync();
        }

        var admin = await SignIn(f, admin: true);
        var bad = await admin.GetAsync("/v1/admin/metrics/visits?from=ieri&to=oggi");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var visits = await Json(admin, "/v1/admin/metrics/visits?" + Window);
        Assert.True(visits.GetProperty("enabled").GetBoolean());
        Assert.NotNull(visits.GetProperty("countingSince").GetString());
        Assert.Equal(2, visits.GetProperty("visits").GetProperty("value").GetInt32());
        Assert.Equal(1, visits.GetProperty("cardsOpened").GetProperty("value").GetInt32());
        Assert.Equal(7, visits.GetProperty("daily").GetArrayLength());
        Assert.Equal("wikipedia", Assert.Single(visits.GetProperty("sources").EnumerateArray().ToList()).GetProperty("source").GetString());
        Assert.Equal("altro", visits.GetProperty("browserLanguages")[0].GetProperty("language").GetString());

        var consultation = await Json(admin, "/v1/admin/metrics/consultation?" + Window);
        var sections = consultation.GetProperty("sections").EnumerateArray().ToDictionary(s => s.GetProperty("section").GetString()!, s => s.GetProperty("count").GetInt32());
        Assert.Equal((1, 0, 1, 0), (sections["parole"], sections["frasi"], sections["atlante"], sections["cultura"]));
        Assert.Equal(word, consultation.GetProperty("words")[0].GetProperty("text").GetString());
        Assert.Equal("sdc", consultation.GetProperty("languages")[0].GetProperty("code").GetString());

        var contributions = await Json(admin, "/v1/admin/metrics/contributions?" + Window);
        Assert.Equal(1, contributions.GetProperty("opened").GetProperty("value").GetInt32());
        Assert.Equal(1, contributions.GetProperty("registrationFormOpened").GetInt32());
        Assert.Equal(["parole", "parola", "detti", "cultura", "voci"],
            contributions.GetProperty("types").EnumerateArray().Select(t => t.GetProperty("type").GetString()!).ToArray());

        var rows = contributions.GetProperty("types").EnumerateArray().Sum(t => t.GetProperty("approved").GetInt32());
        Assert.Equal((1, 1, 1), (rows, contributions.GetProperty("approved").GetInt32(), visits.GetProperty("approved").GetInt32()));

        var technical = await Json(admin, "/v1/admin/metrics/technical?" + Window);
        Assert.Equal(JsonValueKind.Array, technical.GetProperty("routes").ValueKind);
        Assert.Equal(JsonValueKind.Array, technical.GetProperty("rejected429").ValueKind);
    }

    // ---- conservazione -----------------------------------------------------------------------

    private sealed class Rompi : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            command.CommandText.Contains("login_tokens") ? throw new InvalidOperationException("passo rotto apposta") : ValueTask.FromResult(result);
    }

    [Fact]
    public async Task LaScadenzaDelleRicercheNonDipendeDaiPassiDiPrimaEUsaIlGiornoDiRoma()
    {
        // Alle 23:30 UTC a Roma è già domani: la riga di 90 giorni prima di oggi (UTC) è di 91 giorni fa.
        var now = new DateTimeOffset(DateTimeOffset.UtcNow.Date.AddHours(23.5), TimeSpan.Zero);
        var utc = DateOnly.FromDateTime(now.UtcDateTime);
        var term = "rotta" + Guid.NewGuid().ToString("N")[..10];
        await using (var db = _pg.NewDb())
        {
            db.SearchDaily.Add(new SearchDaily { Day = utc.AddDays(-90), Term = term, Found = false, Matched = "", Count = 1, HomeCount = 0, Visitors = 1 });
            await db.SaveChangesAsync();
        }
        await using var broken = new LimbasDb(new DbContextOptionsBuilder<LimbasDb>().UseNpgsql(_pg.ConnectionString).AddInterceptors(new Rompi()).Options);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Cleanup.RunOnceAsync(broken, now, default));
        await using var check = _pg.NewDb();
        Assert.False(await check.SearchDaily.AnyAsync(s => s.Term == term));
    }

    [Fact]
    public async Task LeRicercheRareSparisconoDopoNovantaGiorniETutteDopoVenticinqueMesi()
    {
        // L'ora vera: la pulizia tocca anche il registro dello staff, che il database lascia cancellare solo se vecchio per il suo orologio.
        var now = DateTimeOffset.UtcNow;
        var today = Limbas.Application.CulturePeriod.Today(now);
        var tag = Guid.NewGuid().ToString("N")[..10];
        SearchDaily Row(string name, DateOnly day, int visitors) =>
            new() { Day = day, Term = name + tag, Found = false, Matched = "", Count = 1, HomeCount = 0, Visitors = visitors };
        await using (var db = _pg.NewDb())
        {
            db.SearchDaily.AddRange(Row("rara-vecchia", today.AddDays(-91), 2), Row("rara-recente", today.AddDays(-89), 2),
                Row("comune-vecchia", today.AddDays(-91), 3), Row("comune-antica", today.AddMonths(-25).AddDays(-1), 30));
            db.MetricDaily.Add(new MetricDaily { Day = today.AddMonths(-30), Metric = "prova_" + tag, Dim1 = "", Dim2 = "", Count = 1 });
            await db.SaveChangesAsync();
            await Cleanup.RunOnceAsync(db, now, default);
        }
        await using var check = _pg.NewDb();
        var left = await check.SearchDaily.AsNoTracking().Where(s => s.Term.EndsWith(tag)).Select(s => s.Term).ToListAsync();
        Assert.Equal(new[] { "comune-vecchia" + tag, "rara-recente" + tag }, left.Order().ToArray());
        Assert.True(await check.MetricDaily.AnyAsync(m => m.Metric == "prova_" + tag));
        await check.MetricDaily.Where(m => m.Metric == "prova_" + tag).ExecuteDeleteAsync();
        await check.SearchDaily.Where(s => s.Term.EndsWith(tag)).ExecuteDeleteAsync();
    }
}
