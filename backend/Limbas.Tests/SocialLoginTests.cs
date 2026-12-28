// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Web;

namespace Limbas.Tests;

[Collection("pg")]
public class SocialLoginTests : IAsyncLifetime
{
    private const string Web = "http://limbas.localhost";
    private const string MacondoId = "limbas-macondo";
    private readonly PostgresFixture _pg;
    private readonly FakeOidcProvider _fake;
    private readonly WebApplicationFactory<Program> _factory;

    public SocialLoginTests(PostgresFixture pg)
    {
        _pg = pg;
        _fake = FakeOidcProvider.StartAsync().GetAwaiter().GetResult();
        _factory = Factory(Config());
    }

    public async Task InitializeAsync()
    {
        // La collezione condivide il database: in Production l'API non parte se un altro test ci ha lasciato forme riservate.
        await using var db = _pg.NewDb();
        await Limbas.Infrastructure.ReservedForms.ExcludeAsync(db);
    }
    public async Task DisposeAsync() { _factory.Dispose(); await _fake.DisposeAsync(); }

    private Dictionary<string, string?> Config(bool macondo = true)
    {
        var c = new Dictionary<string, string?>
        {
            ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Web, ["RateLimits:AuthPerHour"] = "1000",
        };
        if (macondo)
        {
            c["Auth:Macondo:ClientId"] = MacondoId; c["Auth:Macondo:ClientSecret"] = "segreto-macondo";
            c["Auth:Macondo:Authority"] = _fake.Issuer("macondo");
        }
        return c;
    }

    private static WebApplicationFactory<Program> Factory(Dictionary<string, string?> config, string env = "Development") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(env);
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(config));
        });

    private HttpClient NewClient(WebApplicationFactory<Program>? f = null)
    {
        var c = (f ?? _factory).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        return c;
    }

    private record Flow(string State, string Nonce, string Cookie, Uri Location, string Provider);

    private async Task<Flow> Start(string provider, string? next = null, WebApplicationFactory<Program>? f = null)
    {
        var res = await NewClient(f).GetAsync($"/v1/auth/{provider}/start" + (next is null ? "" : "?next=" + Uri.EscapeDataString(next)));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var q = HttpUtility.ParseQueryString(res.Headers.Location!.Query);
        var cookie = res.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith($"limbas_oidc_{provider}="));
        return new(q["state"]!, q["nonce"]!, cookie, res.Headers.Location, provider);
    }

    private static string CookieValue(Flow f) => f.Cookie.Split(';')[0];

    /// <summary>Esegue il callback come farebbe il browser; restituisce la risposta (senza seguire il redirect).</summary>
    private async Task<HttpResponseMessage> Callback(Flow f, string? code, string? state = null, bool sendCookie = true, string? error = null)
    {
        var http = NewClient();
        var fields = new Dictionary<string, string>();
        if (code is not null) fields["code"] = code;
        fields["state"] = state ?? f.State;
        if (error is not null) fields["error"] = error;
        var req = new HttpRequestMessage(HttpMethod.Get, $"/v1/auth/{f.Provider}/callback?" + string.Join('&', fields.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}")));
        if (sendCookie) req.Headers.Add("Cookie", CookieValue(f));
        return await http.SendAsync(req);
    }

    private static string Email() => $"social.{Guid.NewGuid():N}@esempio.it";
    private static string Sub() => "sub-" + Guid.NewGuid().ToString("N");

    private string Code(Flow f, string sub, string? email, object? verified = null,
        Func<FakeOidcProvider.Claims, FakeOidcProvider.Claims>? tweak = null)
    {
        var c = new FakeOidcProvider.Claims(sub, email, verified ?? (email is null ? null : true), f.Nonce);
        return _fake.IssueCode(f.Provider, MacondoId, tweak?.Invoke(c) ?? c);
    }

    private static string Where(HttpResponseMessage r) => r.Headers.Location!.ToString();

    private static string? SessionCookie(HttpResponseMessage r) =>
        r.Headers.TryGetValues("Set-Cookie", out var v) ? v.FirstOrDefault(h => h.StartsWith("limbas_session="))?.Split(';')[0] : null;

    // ---- elenco e provider non configurato -------------------------------------------------------

    [Fact]
    public async Task Providers_elenca_solo_quelli_configurati_per_intero()
    {
        var res = await NewClient().GetFromJsonAsync<JsonElement>("/v1/auth/providers");
        Assert.Equal(["macondo"], res.GetProperty("providers").EnumerateArray().Select(x => x.GetString()));

        var config = Config(macondo: false);
        config["Auth:Macondo:ClientId"] = MacondoId;       // incompleto: mancano segreto e Authority
        using var parziale = Factory(config);
        res = await NewClient(parziale).GetFromJsonAsync<JsonElement>("/v1/auth/providers");
        Assert.Empty(res.GetProperty("providers").EnumerateArray());

        using var nessuno = Factory(Config(false));
        res = await NewClient(nessuno).GetFromJsonAsync<JsonElement>("/v1/auth/providers");
        Assert.Empty(res.GetProperty("providers").EnumerateArray());
    }

    [Fact]
    public async Task Provider_non_configurato_o_sconosciuto_risponde_404()
    {
        using var nessuno = Factory(Config(false));
        var c = NewClient(nessuno);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/v1/auth/macondo/start")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/v1/auth/macondo/callback?code=x&state=y")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync("/v1/auth/facebook/start")).StatusCode);
    }

    [Fact]
    public void La_regola_https_delle_authority_di_Macondo_vale_in_Production_e_non_in_Test()
    {
        Assert.Throws<InvalidOperationException>(() => Factory(Config(), "Production").CreateClient());
        using var test = Factory(Config(), "Test");
        test.CreateClient();      // non lancia
    }

    // ---- successo --------------------------------------------------------------------------------

    [Fact]
    public async Task Macondo_primo_accesso_crea_l_utente_apre_la_sessione_e_manda_a_completare_il_profilo()
    {
        var f = await Start("macondo", "/traduci/frase/?lingua=sdc");
        Assert.StartsWith(_fake.Issuer("macondo") + "/authorize?", f.Location.ToString());
        var q = HttpUtility.ParseQueryString(f.Location.Query);
        Assert.Equal("code", q["response_type"]);
        Assert.Equal(MacondoId, q["client_id"]);
        Assert.Equal("openid email", q["scope"]);
        Assert.Equal(Web + "/api/v1/auth/macondo/callback", q["redirect_uri"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Contains("httponly", f.Cookie.ToLowerInvariant()); Assert.Contains("samesite=lax", f.Cookie.ToLowerInvariant());
        Assert.DoesNotContain("secure", f.Cookie.ToLowerInvariant().Replace("samesite", ""));     // Development: come il cookie di sessione

        var email = Email();
        var res = await Callback(f, Code(f, Sub(), email));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal($"{Web}/entra/?next=" + Uri.EscapeDataString("/traduci/frase/?lingua=sdc"), Where(res));
        var session = SessionCookie(res);
        Assert.NotNull(session);

        // PKCE: il verifier arrivato al token endpoint corrisponde alla challenge e il segreto è quello configurato
        var tr = _fake.TokenRequests.Single(t => t["code"].Length > 0 && t["_provider"] == "macondo" && t.GetValueOrDefault("redirect_uri") == Web + "/api/v1/auth/macondo/callback" && t["client_id"] == MacondoId
            && Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(t["code_verifier"]))).Replace('+', '-').Replace('/', '_').TrimEnd('=') == q["code_challenge"]);
        Assert.Equal("segreto-macondo", tr["client_secret"]);

        await using var db = _pg.NewDb();
        var u = await db.Users.SingleAsync(x => x.NormalizedEmail == email);
        Assert.NotNull(u.EmailConfirmedAt);
        Assert.Single(await db.ExternalLogins.Where(l => l.UserId == u.Id && l.Provider == "macondo").ToListAsync());

        var me = NewClient(); me.DefaultRequestHeaders.Add("Cookie", session);
        Assert.Equal(email, (await me.GetFromJsonAsync<JsonElement>("/v1/me")).GetProperty("email").GetString());
    }

    // ---- state, nonce, token ---------------------------------------------------------------------

    private async Task AssertErrore(HttpResponseMessage res, string codice)
    {
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith($"{Web}/entra/?errore={codice}", Where(res));
        Assert.Null(SessionCookie(res));
        Assert.DoesNotContain("@", Where(res));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task State_sbagliato_e_non_riuscito_cookie_mancante_e_altro_browser()
    {
        var f = await Start("macondo");
        await AssertErrore(await Callback(f, Code(f, Sub(), Email()), state: "inventato"), "non_riuscito");
        var g = await Start("macondo");
        await AssertErrore(await Callback(g, Code(g, Sub(), Email()), sendCookie: false), "altro_browser");
        // il cookie di un altro flusso non lega questo state
        var h = await Start("macondo"); var altro = await Start("macondo");
        var res = await NewClient().SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/v1/auth/macondo/callback?code={Code(h, Sub(), Email())}&state={h.State}") { Headers = { { "Cookie", CookieValue(altro) } } });
        await AssertErrore(res, "non_riuscito");
    }

    [Fact]
    public async Task Lo_state_si_usa_una_volta_sola()
    {
        var f = await Start("macondo");
        var email = Email();
        Assert.NotNull(SessionCookie(await Callback(f, Code(f, Sub(), email))));
        await AssertErrore(await Callback(f, Code(f, Sub(), email)), "non_riuscito");
    }

    [Fact]
    public async Task Lo_state_scaduto_non_vale()
    {
        var f = await Start("macondo");
        await using (var db = _pg.NewDb())
            await db.ExternalLoginStates.Where(s => s.StateHash == Limbas.Infrastructure.ProjectTokens.Hash(f.State)).ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await AssertErrore(await Callback(f, Code(f, Sub(), Email())), "non_riuscito");
    }

    [Fact]
    public async Task Id_token_non_valido_e_non_riuscito_e_non_crea_nulla()
    {
        var casi = new (string Nome, Func<FakeOidcProvider.Claims, FakeOidcProvider.Claims> Tweak)[]
        {
            ("nonce errato", c => c with { Nonce = "altro" }),
            ("firma errata", c => c with { WrongSignature = true }),
            ("audience errata", c => c with { Audience = "un-altro-client" }),
            ("scaduto", c => c with { Expired = true }),
        };
        foreach (var (nome, tweak) in casi)
        {
            var f = await Start("macondo");
            var email = Email();
            await AssertErrore(await Callback(f, Code(f, Sub(), email, tweak: tweak)), "non_riuscito");
            await using var db = _pg.NewDb();
            Assert.False(await db.Users.AnyAsync(u => u.NormalizedEmail == email), nome);
        }
    }

    [Fact]
    public async Task Code_rifiutato_dal_provider_e_non_riuscito_e_annullamento_e_annullato()
    {
        var f = await Start("macondo");
        await AssertErrore(await Callback(f, "code-inesistente"), "non_riuscito");
        var g = await Start("macondo");
        await AssertErrore(await Callback(g, null, error: "user_cancelled_authorize"), "annullato");
        var h = await Start("macondo");
        await AssertErrore(await Callback(h, null, error: "access_denied"), "annullato");
    }

    // ---- regole dell'account ---------------------------------------------------------------------

    [Fact]
    public async Task Email_non_verificata_o_assente_con_subject_sconosciuto_e_email_mancante()
    {
        var f = await Start("macondo"); var email = Email();
        await AssertErrore(await Callback(f, Code(f, Sub(), email, verified: false)), "email_mancante");
        var g = await Start("macondo");
        await AssertErrore(await Callback(g, Code(g, Sub(), null)), "email_mancante");
        var h = await Start("macondo");
        await AssertErrore(await Callback(h, Code(h, Sub(), email, verified: "false")), "email_mancante");
        await using var db = _pg.NewDb();
        Assert.False(await db.Users.AnyAsync(u => u.NormalizedEmail == email));
    }

    [Fact]
    public async Task Utente_mai_confermato_si_collega_ma_sessioni_e_link_pendenti_vengono_invalidati()
    {
        var email = $"social.{Guid.NewGuid():N}@esempio.it"; var id = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            // Registrazione con password mai confermata: chi l'ha fatta non deve poter entrare dopo che il proprietario ha usato Macondo.
            db.Users.Add(new User { Id = id, Email = email, CreatedAt = DateTimeOffset.UtcNow, Username = "intruso." + id.ToString("N")[..8], PasswordHash = PasswordHasher.Hash("la-password-dell-intruso") });
            db.LoginTokens.Add(new LoginToken { Id = Guid.NewGuid(), UserId = id, TokenHash = "h" + Guid.NewGuid().ToString("N"), ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), Purpose = TokenPurposes.ConfirmEmail });
            db.Sessions.Add(new Session { Id = Guid.NewGuid(), UserId = id, TokenHash = "s" + Guid.NewGuid().ToString("N"), CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
        }
        var f = await Start("macondo");
        var res = await Callback(f, Code(f, Sub(), email));
        Assert.NotNull(SessionCookie(res));
        await using var db2 = _pg.NewDb();
        var tolto = await db2.Users.SingleAsync(u => u.Id == id);
        Assert.NotNull(tolto.EmailConfirmedAt);
        Assert.Null(tolto.PasswordHash); Assert.Null(tolto.Username);
        Assert.False(await db2.LoginTokens.AnyAsync(t => t.UserId == id));
        Assert.Equal(1, await db2.Sessions.CountAsync(s => s.UserId == id));      // solo quella appena aperta
        Assert.Single(await db2.ExternalLogins.Where(l => l.UserId == id).ToListAsync());
    }

    [Fact]
    public async Task Utente_sospeso_non_entra_ne_per_email_ne_per_subject_noto()
    {
        var email = Email(); var sub = Sub(); var id = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            db.Users.Add(new User { Id = id, Email = email, CreatedAt = DateTimeOffset.UtcNow, EmailConfirmedAt = DateTimeOffset.UtcNow, IsSuspended = true });
            await db.SaveChangesAsync();
        }
        var f = await Start("macondo");
        await AssertErrore(await Callback(f, Code(f, sub, email)), "sospeso");

        await using (var db = _pg.NewDb())
        {
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, false));
            db.ExternalLogins.Add(new ExternalLogin { Id = Guid.NewGuid(), UserId = id, Provider = "macondo", Subject = sub, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
        }
        var g = await Start("macondo");
        await AssertErrore(await Callback(g, Code(g, sub, null)), "sospeso");
    }

    [Fact]
    public async Task Due_callback_insieme_per_lo_stesso_account_nuovo_danno_un_solo_utente_e_un_solo_collegamento()
    {
        var sub = Sub(); var email = Email();
        var flows = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Start("macondo")));
        var risposte = await Task.WhenAll(flows.Select(f => Callback(f, Code(f, sub, email))));
        Assert.All(risposte, r => Assert.NotNull(SessionCookie(r)));
        await using var db = _pg.NewDb();
        var u = await db.Users.SingleAsync(x => x.NormalizedEmail == email);
        Assert.Single(await db.ExternalLogins.Where(l => l.UserId == u.Id).ToListAsync());
    }

    [Fact]
    public async Task Il_timeout_del_provider_e_non_riuscito_e_non_un_500()
    {
        using var lenta = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(Config()));
            b.ConfigureServices(s => s.AddHttpClient(OidcClient.HttpClientName, c => c.Timeout = TimeSpan.FromMilliseconds(300)));
        });
        _fake.TokenDelay = TimeSpan.FromSeconds(3);
        try
        {
            var f = await Start("macondo", f: lenta);
            var req = new HttpRequestMessage(HttpMethod.Get, $"/v1/auth/macondo/callback?code={Code(f, Sub(), Email())}&state={f.State}") { Headers = { { "Cookie", CookieValue(f) } } };
            await AssertErrore(await NewClient(lenta).SendAsync(req), "non_riuscito");
        }
        finally { _fake.TokenDelay = TimeSpan.Zero; }
    }

    [Fact]
    public async Task Start_ha_un_limite_suo_e_i_callback_e_il_link_via_email_non_lo_consumano()
    {
        var config = Config(); config["RateLimits:SocialStartPerHour"] = "2"; config["RateLimits:AuthPerHour"] = "2";
        using var f = Factory(config);
        var c = NewClient(f);
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.Redirect, (await c.GetAsync("/v1/auth/macondo/start")).StatusCode);
        var oltre = await c.GetAsync("/v1/auth/macondo/start");
        Assert.Equal(HttpStatusCode.Redirect, oltre.StatusCode);
        Assert.Equal($"{Web}/entra/?errore=troppi_tentativi", oltre.Headers.Location!.ToString());

        // nessun limite sui callback (5 > 2) e il secchio del link via email è intatto
        for (var i = 0; i < 5; i++)
        {
            var r = await c.GetAsync("/v1/auth/macondo/callback?code=x&state=y");
            Assert.StartsWith($"{Web}/entra/?errore=non_riuscito", r.Headers.Location!.ToString());
        }
        var link = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/password/forgot") { Content = JsonContent.Create(new { email = Email() }), Headers = { { "Origin", Web } } };
        Assert.Equal(HttpStatusCode.Accepted, (await c.SendAsync(link)).StatusCode);
    }

    private sealed class Env(string name) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = "/";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public void L_issuer_di_Macondo_e_quello_dichiarato_solo_in_Development_e_Test_e_in_produzione_deve_coincidere()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Macondo:ClientId"] = "m", ["Auth:Macondo:ClientSecret"] = "s", ["Auth:Macondo:Authority"] = "https://macondo.example",
        }).Build();
        Assert.True(new SocialConfig(cfg, new Env("Production")).Providers["macondo"].StrictIssuer);
        Assert.False(new SocialConfig(cfg, new Env("Development")).Providers["macondo"].StrictIssuer);
        Assert.False(new SocialConfig(cfg, new Env("Test")).Providers["macondo"].StrictIssuer);
    }

    // ---- Macondo ---------------------------------------------------------------------------------

    [Fact]
    public async Task Macondo_non_aggancia_un_utente_gia_confermato_ma_si_collega_a_uno_mai_confermato_e_crea_il_nuovo()
    {
        var email = Email(); var id = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            db.Users.Add(new User { Id = id, Email = email, CreatedAt = DateTimeOffset.UtcNow, EmailConfirmedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var n = await Start("macondo");
        await AssertErrore(await Callback(n, Code(n, Sub(), email, verified: false)), "email_mancante");
        var f = await Start("macondo");
        await AssertErrore(await Callback(f, Code(f, Sub(), email)), "usa_email");
        await using (var db2 = _pg.NewDb()) Assert.False(await db2.ExternalLogins.AnyAsync(l => l.UserId == id));

        // mai confermato: nessun proprietario da difendere, si collega (e sessioni e link pendenti saltano)
        var libero = Email(); var idLibero = Guid.NewGuid();
        await using (var db3 = _pg.NewDb())
        {
            db3.Users.Add(new User { Id = idLibero, Email = libero, CreatedAt = DateTimeOffset.UtcNow });
            await db3.SaveChangesAsync();
        }
        var g = await Start("macondo");
        Assert.NotNull(SessionCookie(await Callback(g, Code(g, Sub(), libero))));
        await using var db4 = _pg.NewDb();
        Assert.Single(await db4.ExternalLogins.Where(l => l.UserId == idLibero && l.Provider == "macondo").ToListAsync());

        // account nuovo, e poi (macondo, subject) noto: sempre ammessi
        var sub = Sub(); var nuovo = Email();
        var h = await Start("macondo");
        Assert.NotNull(SessionCookie(await Callback(h, Code(h, sub, nuovo))));
        var i = await Start("macondo");
        Assert.NotNull(SessionCookie(await Callback(i, Code(i, sub, null))));
    }

    [Fact]
    public async Task Macondo_non_ha_il_callback_post()
    {
        var c = NewClient();
        var post = new HttpRequestMessage(HttpMethod.Post, "/v1/auth/macondo/callback") { Content = new FormUrlEncodedContent([]), Headers = { { "Origin", Web } } };
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await c.SendAsync(post)).StatusCode);
    }

    [Fact]
    public async Task Macondo_con_BackchannelBase_legge_discovery_jwks_e_token_all_indirizzo_di_servizio_e_si_fida_dell_issuer_dichiarato()
    {
        // L'indirizzo pubblico non risponde; il server parla con il doppio a BackchannelBase, e l'authorize resta quello dichiarato.
        var config = Config();
        config["Auth:Macondo:Authority"] = "http://macondo.invalid:9/macondo";
        config["Auth:Macondo:BackchannelBase"] = _fake.BaseUrl;
        using var f2 = Factory(config);
        var f = await Start("macondo", f: f2);
        Assert.StartsWith(_fake.Issuer("macondo") + "/authorize?", f.Location.ToString());
        var res = await NewClient(f2).SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/v1/auth/macondo/callback?code={Code(f, Sub(), Email())}&state={f.State}") { Headers = { { "Cookie", CookieValue(f) } } });
        Assert.NotNull(SessionCookie(res));
    }

    [Fact]
    public async Task Macondo_senza_authority_non_c_e_e_le_regole_di_produzione_valgono()
    {
        var senza = Config(); senza["Auth:Macondo:Authority"] = "";
        using (var f = Factory(senza, "Production"))
            Assert.Equal("{\"providers\":[]}", await f.CreateClient().GetStringAsync("/v1/auth/providers"));

        var http = Config(); http["Auth:Macondo:Authority"] = "http://macondo.example";
        Assert.Throws<InvalidOperationException>(() => Factory(http, "Production").CreateClient());
        var https = Config(); https["Auth:Macondo:Authority"] = "https://macondo.example";
        using (var f = Factory(https, "Production")) f.CreateClient();                                        // non lancia
        https["Auth:Macondo:BackchannelBase"] = "http://host.docker.internal:15131";
        Assert.Throws<InvalidOperationException>(() => Factory(https, "Production").CreateClient());
    }

    // ---- next, origin, cancellazione -------------------------------------------------------------

    [Theory]
    [InlineData("//evil.example/x")]
    [InlineData("/\\evil.example")]
    [InlineData("\\\\evil.example")]
    [InlineData("https://evil.example/")]
    [InlineData("evil.example")]
    [InlineData("/a\tb")]
    [InlineData("/a\nb")]
    [InlineData("")]
    public void Next_non_locale_ripiega_sulla_home(string next) => Assert.Equal("/", SocialLoginService.SafeNext(next));

    [Theory]
    [InlineData("/traduci/frase/?lingua=sdc")]
    [InlineData("/revisione/")]
    public void Next_locale_resta_com_e(string next) => Assert.Equal(next, SocialLoginService.SafeNext(next));

    [Fact]
    public async Task Next_malevolo_non_esce_mai_dal_sito()
    {
        var f = await Start("macondo", "//evil.example/x");
        var res = await Callback(f, Code(f, Sub(), Email()));
        Assert.Equal($"{Web}/entra/?next=" + Uri.EscapeDataString("/"), Where(res));
    }

    [Fact]
    public async Task Il_controllo_Origin_non_esenta_nessun_POST()
    {
        var c = NewClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = "a@b.it" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/v1/auth/macondo/callback", new FormUrlEncodedContent([]))).StatusCode);     // POST senza Origin: sempre 403
    }

    [Fact]
    public async Task Cancellare_l_account_toglie_anche_gli_accessi_esterni()
    {
        var f = await Start("macondo"); var email = Email();
        var session = SessionCookie(await Callback(f, Code(f, Sub(), email)))!;
        Guid uid;
        await using (var db = _pg.NewDb())
        {
            uid = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
            db.ExternalLogins.Add(new ExternalLogin { Id = Guid.NewGuid(), UserId = uid, Provider = "macondo", Subject = Sub(), CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var del = new HttpRequestMessage(HttpMethod.Delete, "/v1/me") { Headers = { { "Cookie", session }, { "Origin", Web } } };
        Assert.Equal(HttpStatusCode.NoContent, (await NewClient().SendAsync(del)).StatusCode);
        await using var db2 = _pg.NewDb();
        Assert.False(await db2.ExternalLogins.AnyAsync(l => l.UserId == uid));
        Assert.StartsWith("anonimo-", (await db2.Users.SingleAsync(u => u.Id == uid)).Email);
    }
}
