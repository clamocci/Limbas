// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Registrazione, conferma dell'email una volta sola, accesso con username o email e password, password dimenticata.</summary>
[Collection("pg")]
public class AccessoConPasswordTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly WebApplicationFactory<Program> _factory;

    public AccessoConPasswordTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = Factory(new() { ["RateLimits:AuthPerHour"] = "1000", ["RateLimits:LoginPerHour"] = "1000" });
    }

    private WebApplicationFactory<Program> Factory(Dictionary<string, string?> extra) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin }.Concat(extra)));
        b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
    });

    public void Dispose() => _factory.Dispose();

    private HttpClient NewClient(WebApplicationFactory<Program>? f = null)
    {
        var c = (f ?? _factory).CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        return c;
    }

    private static string Email(string tag = "a") => $"{tag}.{Guid.NewGuid():N}@esempio.it";
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static object Reg(string email, string? username = null, string? password = null, bool terms = true, bool age = true, string? next = null) =>
        new { email, username = username ?? Accesso.NuovoUsername(), password = password ?? Accesso.Password, acceptTerms = terms, over14 = age, next };

    private Task<HttpResponseMessage> Register(HttpClient c, string email, string? username = null, string? password = null) =>
        c.PostAsJsonAsync("/v1/auth/register", Reg(email, username, password));

    private Task<HttpResponseMessage> Login(HttpClient c, string identifier, string? password = null) =>
        c.PostAsJsonAsync("/v1/auth/login", new { identifier, password = password ?? Accesso.Password });

    /// <summary>Un account già confermato, con la sua password.</summary>
    private async Task<(string Email, string Username)> Account(string tag = "c")
    {
        var email = Email(tag);
        var username = await Accesso.EntraAsync(NewClient(), _mail, email);
        return (email, username);
    }

    // ---- registrazione ------------------------------------------------------------------------

    [Fact]
    public async Task La_registrazione_crea_un_account_non_confermato_che_non_entra_fino_alla_conferma()
    {
        var c = NewClient();
        var email = Email();
        var username = Accesso.NuovoUsername();
        var res = await Register(c, email, username);
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        Assert.False(res.Headers.Contains("Set-Cookie"));                                    // nessuna sessione prima della conferma
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, username)).StatusCode);   // non confermato: non entra
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, email)).StatusCode);

        await using (var db = _pg.NewDb())
        {
            var u = await db.Users.SingleAsync(x => x.NormalizedEmail == email);
            Assert.Null(u.EmailConfirmedAt);
            Assert.Equal(username, u.Username);
            Assert.NotNull(u.ConsentAt);                                                      // i consensi si danno qui, una volta sola
        }
        var token = Accesso.TokenDi(_mail, email);
        var conferma = await c.PostAsJsonAsync("/v1/auth/confirm", new { token, password = Accesso.Password });
        Assert.Equal(HttpStatusCode.OK, conferma.StatusCode);
        Assert.False(conferma.Headers.Contains("Set-Cookie"));                                // il link non apre una sessione
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(c, username)).StatusCode);
        var me = await J(await c.GetAsync("/v1/me"));
        Assert.Equal(username, me.GetProperty("username").GetString());
        Assert.True(me.GetProperty("hasPassword").GetBoolean());
        Assert.False(me.GetProperty("profileComplete").GetBoolean());                        // manca ancora il soprannome
        Assert.True(me.GetProperty("consentGiven").GetBoolean());

        var fresh = NewClient();                                                              // ora entra con username e con email
        Assert.Equal(HttpStatusCode.OK, (await Login(fresh, username)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), email.ToUpperInvariant())).StatusCode);
    }

    [Fact]
    public async Task La_registrazione_rifiuta_dati_non_validi_con_codici_chiusi()
    {
        var c = NewClient();
        async Task<string[]> Errori(object body)
        {
            var res = await c.PostAsJsonAsync("/v1/auth/register", body);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            return (await J(res)).GetProperty("errors").EnumerateArray().Select(e => e.GetString()!).ToArray();
        }
        var e = Email();
        Assert.Contains("password_too_short", await Errori(Reg(e, password: "corta1")));
        Assert.Contains("password_too_long", await Errori(Reg(e, password: new string('x', 129) + "1")));
        Assert.Contains("password_too_common", await Errori(Reg(e, password: "password123")));
        Assert.Contains("password_too_common", await Errori(Reg(e, password: "PassWord123")));          // anche in un'altra forma
        Assert.Contains("password_too_common", await Errori(Reg(e, password: "aaaaaaaaaaaa")));
        Assert.Contains("password_like_identity", await Errori(Reg(e, username: "mariarossi77", password: "MariaRossi77")));
        Assert.Contains("password_like_identity", await Errori(Reg("mariarossi.77@esempio.it", password: "mariarossi.77@esempio.it")));
        foreach (var u in new[] { "ab", new string('a', 31), "con spazio", "con@chiocciola", "àccento", "x/y", "" })
            Assert.Contains("username_invalid", await Errori(Reg(e, username: u)));
        Assert.Contains("terms_required", await Errori(Reg(e, terms: false)));
        Assert.Contains("age_required", await Errori(Reg(e, age: false)));
        foreach (var bad in new[] { "", "senza-chiocciola", "a@", "  " })
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/register", Reg(bad))).StatusCode);
        // nessun errore ha dato un account
        await using var db = _pg.NewDb();
        Assert.False(await db.Users.AnyAsync(u => u.NormalizedEmail == e));
    }

    [Fact]
    public async Task Una_password_di_128_caratteri_senza_regole_di_composizione_va_bene()
    {
        var c = NewClient();
        var email = Email();
        var lunga = new string('x', 64) + new string('y', 64);
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, email, password: lunga)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, Email(), password: "solo minuscole e spazi")).StatusCode);
    }

    [Fact]
    public async Task Lo_username_e_unico_senza_distinguere_le_maiuscole_e_la_risposta_non_dice_se_l_email_esiste()
    {
        var (emailEsistente, username) = await Account("dup");
        var c = NewClient();
        var doppio = await Register(c, Email(), username.ToUpperInvariant());
        Assert.Equal(HttpStatusCode.Conflict, doppio.StatusCode);
        Assert.Equal("username_taken", (await J(doppio)).GetProperty("error").GetString());

        // stesso username preso, con un indirizzo che esiste già e con uno nuovo: la risposta è identica
        var conEsistente = await Register(c, emailEsistente, username);
        Assert.Equal(HttpStatusCode.Conflict, conEsistente.StatusCode);
        Assert.Equal(await doppio.Content.ReadAsStringAsync(), await conEsistente.Content.ReadAsStringAsync());

        await using var db = _pg.NewDb();                                                    // lo username salvato è in minuscolo
        Assert.Equal(username, (await db.Users.SingleAsync(u => u.NormalizedEmail == emailEsistente)).Username);
        Assert.Equal(username, username.ToLowerInvariant());
    }

    [Fact]
    public async Task Un_indirizzo_gia_registrato_e_confermato_riceve_un_avviso_e_la_risposta_non_cambia()
    {
        var (email, username) = await Account("gia");
        var c = NewClient();
        var nuovo = await Register(c, Email("nuovo"));
        var prima = _mail.Sent.Count;
        var esistente = await Register(c, email.ToUpperInvariant(), Accesso.NuovoUsername(), "un-altra-password-lunga");
        Assert.Equal(nuovo.StatusCode, esistente.StatusCode);
        Assert.Equal(await nuovo.Content.ReadAsStringAsync(), await esistente.Content.ReadAsStringAsync());

        var avviso = _mail.Sent.Skip(prima).Single(m => m.To == email);
        Assert.DoesNotContain("token=", avviso.Body);                                         // niente link di conferma: non c'è niente da confermare
        Assert.Contains("hai già un account", avviso.Subject + avviso.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Password dimenticata", avviso.Body);
        // niente è cambiato: la password di prima vale ancora, quella nuova no
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), username)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewClient(), username, "un-altra-password-lunga")).StatusCode);
    }

    [Fact]
    public async Task Rifare_la_registrazione_prima_di_confermare_sostituisce_i_dati_e_il_vecchio_link_non_vale_piu()
    {
        var c = NewClient();
        var email = Email("ri");
        await Register(c, email, "primo.nome");
        var vecchio = Accesso.TokenDi(_mail, email);
        await Register(c, email, "secondo.nome", "altra-password-lunga-1");
        var nuovo = Accesso.TokenDi(_mail, email);
        Assert.NotEqual(vecchio, nuovo);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token = vecchio, password = "altra-password-lunga-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token = nuovo, password = "altra-password-lunga-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), "secondo.nome", "altra-password-lunga-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewClient(), "primo.nome")).StatusCode);
        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.Users.CountAsync(u => u.NormalizedEmail == email));
    }

    [Fact]
    public async Task Sul_database_resta_solo_l_hash_della_password_e_del_link_e_il_link_dura_30_minuti()
    {
        var email = Email("h");
        var c = NewClient();
        var res = await Register(c, email);
        Assert.DoesNotContain(Accesso.Password, await res.Content.ReadAsStringAsync());
        var token = Accesso.TokenDi(_mail, email);
        await using var db = _pg.NewDb();
        var u = await db.Users.SingleAsync(x => x.NormalizedEmail == email);
        Assert.StartsWith($"pbkdf2-sha256${PasswordHasher.Iterations}$", u.PasswordHash);
        Assert.Equal(600_000, PasswordHasher.Iterations);
        Assert.DoesNotContain(Accesso.Password, u.PasswordHash!);
        var t = await db.LoginTokens.SingleAsync(x => x.UserId == u.Id);
        Assert.NotEqual(token, t.TokenHash);
        Assert.Equal(TokenPurposes.ConfirmEmail, t.Purpose);
        Assert.InRange((t.ExpiresAt - DateTimeOffset.UtcNow).TotalMinutes, 29, 30.1);
        Assert.Contains("/entra/conferma/?token=", _mail.Sent.Last(m => m.To == email).Body);
        // stessa password, sale diverso
        var altro = Email("h2");
        await Register(c, altro);
        Assert.NotEqual(u.PasswordHash, (await db.Users.SingleAsync(x => x.NormalizedEmail == altro)).PasswordHash);
    }

    [Fact]
    public async Task L_hash_si_aggiorna_ai_parametri_di_adesso_al_primo_accesso()
    {
        var (email, username) = await Account("rh");
        await using (var db = _pg.NewDb())
            await db.Users.Where(u => u.NormalizedEmail == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, PasswordHasher.Hash(Accesso.Password, 1000)));
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), username)).StatusCode);
        await using var db2 = _pg.NewDb();
        Assert.StartsWith($"pbkdf2-sha256${PasswordHasher.Iterations}$", (await db2.Users.SingleAsync(u => u.NormalizedEmail == email)).PasswordHash);
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), username)).StatusCode);
    }

    [Fact]
    public async Task Il_confronto_dell_hash_e_corretto_e_formati_strani_non_fanno_danni()
    {
        var h = PasswordHasher.Hash("una-password-di-prova");
        Assert.True(PasswordHasher.Verify("una-password-di-prova", h));
        Assert.False(PasswordHasher.Verify("una-password-di-prov", h));
        foreach (var strano in new[] { null, "", "x", "pbkdf2-sha256$0$AA$AA", "pbkdf2-sha256$600000$!!$!!", "pbkdf2-sha256$99999999999$AAAAAAAAAAAAAAAA$AAAAAAAAAAAAAAAAAAAAAA==", "altro$600000$AAAAAAAAAAAAAAAA$AAAAAAAAAAAAAAAAAAAAAA==" })
            Assert.False(PasswordHasher.Verify("x", strano));
        Assert.False(PasswordHasher.NeedsRehash(h));
    }

    [Fact]
    public async Task Un_next_valido_finisce_nel_link_codificato_e_uno_malevolo_si_ignora()
    {
        var c = NewClient();
        var email = Email("n");
        await c.PostAsJsonAsync("/v1/auth/register", Reg(email, next: "/parole/parola/?lingua=sdc"));
        Assert.Matches(@"^http://limbas\.localhost/entra/conferma/\?token=lnk_[A-Za-z0-9_\-]+&next=%2Fparole%2Fparola%2F%3Flingua%3Dsdc$", LinkLine(email));
        foreach (var next in new[] { "//sito-cattivo.example", "/\\sito-cattivo.example", "https://sito-cattivo.example/", "javascript:alert(1)", "/a\u0000b", "parole/", "/" + new string('a', 512) })
        {
            var m = Email("m");
            Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsJsonAsync("/v1/auth/register", Reg(m, next: next))).StatusCode);
            Assert.Matches(@"^http://limbas\.localhost/entra/conferma/\?token=lnk_[A-Za-z0-9_\-]+$", LinkLine(m));
        }
        var s = Email("s");
        await c.PostAsJsonAsync("/v1/auth/register", Reg(s));
        Assert.Matches(@"^http://limbas\.localhost/entra/conferma/\?token=lnk_[A-Za-z0-9_\-]+$", LinkLine(s));
    }

    private string LinkLine(string email) =>
        _mail.Sent.Last(m => m.To == email).Body.Split('\n').Single(l => l.Contains("/entra/")).Trim();

    // ---- link: uno scopo, un uso ---------------------------------------------------------------

    [Fact]
    public async Task L_amministratore_senza_password_riceve_all_avvio_il_link_per_sceglierla_e_un_solo_link_alla_volta()
    {
        var admin = Email("adm");
        var f = Factory(new() { ["Admin:Email"] = admin });
        using (var c = f.CreateClient()) { }                       // l'avvio crea l'amministratore; il link parte subito dopo, senza bloccarlo
        await Attende(admin);
        var primo = _mail.Sent.Where(m => m.To == admin && m.Body.Contains("/entra/nuova-password/")).ToList();
        Assert.Single(primo);
        f.Dispose();
        using (var g = Factory(new() { ["Admin:Email"] = admin })) { using var c2 = g.CreateClient(); await Task.Delay(1500); }       // riavvio con il link ancora valido: niente secondo messaggio
        Assert.Single(_mail.Sent, m => m.To == admin && m.Body.Contains("/entra/nuova-password/"));

        var token = Accesso.TokenDi(_mail, admin, "/entra/nuova-password/");
        var nc = NewClient();
        Assert.Equal(HttpStatusCode.NoContent, (await nc.PostAsJsonAsync("/v1/auth/password/reset", new { token, password = "una-password-scelta-da-me-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await nc.PostAsJsonAsync("/v1/auth/password/reset", new { token, password = "una-password-scelta-da-me-2" })).StatusCode);   // una volta sola
        using (var h = Factory(new() { ["Admin:Email"] = admin })) { using var c3 = h.CreateClient(); await Task.Delay(1500); }        // con la password scelta non arriva altro
        Assert.Single(_mail.Sent, m => m.To == admin && m.Body.Contains("/entra/nuova-password/"));
    }

    private async Task Attende(string to)
    {
        for (var i = 0; i < 100 && !_mail.Sent.Any(m => m.To == to); i++) await Task.Delay(100);
    }

    private sealed class FailingSender : IEmailSender
    {
        public Task<bool> SendAsync(string to, string subject, string textBody, CancellationToken ct) => throw new InvalidOperationException("posta guasta");
    }

    [Fact]
    public async Task Se_l_invio_al_primo_amministratore_fallisce_non_resta_un_link_valido_e_il_prossimo_avvio_riprova()
    {
        var admin = Email("admf");
        using (var f = Factory(new() { ["Admin:Email"] = admin }).WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IEmailSender>(new FailingSender()))))
        {
            using var c = f.CreateClient();
            await Task.Delay(2000);
        }
        await using (var db = _pg.NewDb())
        {
            var uid = await db.Users.Where(u => u.NormalizedEmail == admin).Select(u => u.Id).SingleAsync();
            Assert.False(await db.LoginTokens.AnyAsync(t => t.UserId == uid && t.Purpose == TokenPurposes.ResetPassword && t.UsedAt == null));
        }
        using (var g = Factory(new() { ["Admin:Email"] = admin })) { using var c2 = g.CreateClient(); await Attende(admin); }
        Assert.Single(_mail.Sent, m => m.To == admin && m.Body.Contains("/entra/nuova-password/"));
    }

    [Fact]
    public async Task Pre_hijacking_chi_possiede_la_casella_non_conferma_l_account_dell_attaccante()
    {
        var vittima = Email("v");
        var attaccante = NewClient();
        const string passwordAttaccante = "la-password-dell-attaccante-1";
        await Register(attaccante, vittima, "attaccante.x", passwordAttaccante);
        var token = Accesso.TokenDi(_mail, vittima);

        // la vittima ha il link ma non conosce la password: senza o con una sua password non conferma e il link resta buono
        var v = NewClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsJsonAsync("/v1/auth/confirm", new { token, password = "la-password-della-vittima-1" })).StatusCode);
        await using (var db = _pg.NewDb())
            Assert.Null((await db.Users.SingleAsync(x => x.NormalizedEmail == vittima)).EmailConfirmedAt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(attaccante, "attaccante.x", passwordAttaccante)).StatusCode);

        // chi sa la password (la persona che si è registrata davvero) conferma, ma il link non apre nessuna sessione
        var conferma = await v.PostAsJsonAsync("/v1/auth/confirm", new { token, password = passwordAttaccante });
        Assert.Equal(HttpStatusCode.OK, conferma.StatusCode);
        Assert.False(conferma.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await v.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Una_registrazione_insieme_alla_conferma_non_scrive_sopra_l_account_confermato()
    {
        for (var i = 0; i < 6; i++)
        {
            var email = Email("race");
            var proprio = "race" + Guid.NewGuid().ToString("N")[..8];
            await Register(NewClient(), email, proprio);
            var token = Accesso.TokenDi(_mail, email);
            var conferma = NewClient().PostAsJsonAsync("/v1/auth/confirm", new { token, password = Accesso.Password });
            var attacco = Register(NewClient(), email, "att" + Guid.NewGuid().ToString("N")[..8], "la-password-dell-attaccante-1");
            await Task.WhenAll(conferma, attacco);
            await using var db = _pg.NewDb();
            var u = await db.Users.SingleAsync(x => x.NormalizedEmail == email);
            if (u.EmailConfirmedAt is not null)
            {
                // confermato: lo username e la password sono quelli di chi ha confermato, mai quelli dell'attaccante
                Assert.Equal(proprio, u.Username);
                Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), proprio)).StatusCode);
                Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewClient(), proprio, "la-password-dell-attaccante-1")).StatusCode);
            }
        }
    }

    [Fact]
    public async Task Login_CSRF_il_link_dell_attaccante_non_fa_entrare_la_vittima_con_l_account_dell_attaccante()
    {
        var email = Email("csrf");
        await Register(NewClient(), email, "csrf.attaccante");
        var token = Accesso.TokenDi(_mail, email);
        var browserVittima = NewClient();
        var res = await browserVittima.PostAsJsonAsync("/v1/auth/confirm", new { token });          // la vittima apre il link dell'attaccante
        Assert.False(res.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browserVittima.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Il_link_di_conferma_si_usa_una_volta_sola_anche_con_richieste_insieme()
    {
        var c = NewClient();
        var email = Email("d");
        await Register(c, email);
        var token = Accesso.TokenDi(_mail, email);
        var risultati = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => NewClient().PostAsJsonAsync("/v1/auth/confirm", new { token, password = Accesso.Password })));
        Assert.Equal(1, risultati.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [Fact]
    public async Task Un_link_di_conferma_scaduto_non_vale()
    {
        var c = NewClient();
        var email = Email("e");
        await Register(c, email);
        var token = Accesso.TokenDi(_mail, email);
        await using (var db = _pg.NewDb())
            await db.LoginTokens.Where(t => t.TokenHash == ProjectTokens.Hash(token)).ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token = "lnk_inventato" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Un_link_con_lo_scopo_sbagliato_non_apre_niente()
    {
        var (email, username) = await Account("sc");
        var c = NewClient();
        await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email });
        await _factory.PostaFatta();
        var reset = Accesso.TokenDi(_mail, email, "/entra/nuova-password/");
        // il link della nuova password non apre una sessione...
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token = reset })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
        // ...e quello di conferma non cambia la password
        var altra = Email("sc2");
        await Register(c, altra);
        var conferma = Accesso.TokenDi(_mail, altra);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/password/reset", new { token = conferma, password = "una-password-nuova-lunga" })).StatusCode);
        // i vecchi link dell'accesso senza password (scopo «login») e quelli di avviso non valgono per niente
        var vecchio = "lnk_" + Guid.NewGuid().ToString("N");
        var avviso = "lnk_" + Guid.NewGuid().ToString("N");
        await using (var db = _pg.NewDb())
        {
            var uid = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
            db.LoginTokens.AddRange(
                new LoginToken { Id = Guid.NewGuid(), UserId = uid, TokenHash = ProjectTokens.Hash(vecchio), ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), Purpose = TokenPurposes.Legacy },
                new LoginToken { Id = Guid.NewGuid(), UserId = uid, TokenHash = ProjectTokens.Hash(avviso), ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(20), Purpose = TokenPurposes.Notice });
            await db.SaveChangesAsync();
        }
        foreach (var t in new[] { vecchio, avviso })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token = t })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/password/reset", new { token = t, password = "una-password-nuova-lunga" })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), username)).StatusCode);       // la password di prima è intatta
    }

    [Fact]
    public async Task Il_vecchio_accesso_con_link_non_esiste_piu()
    {
        var res = await NewClient().PostAsJsonAsync("/v1/auth/link", new { email = Email() });
        Assert.True(res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
    }

    // ---- accesso ---------------------------------------------------------------------------------

    [Fact]
    public async Task Lo_stesso_errore_per_sconosciuto_password_sbagliata_non_confermato_e_sospeso()
    {
        var (email, username) = await Account("er");
        var pendente = Email("pe"); var nomePendente = Accesso.NuovoUsername();
        await Register(NewClient(), pendente, nomePendente);
        var (emailSosp, nomeSosp) = await Account("so");
        await using (var db = _pg.NewDb()) await db.Users.Where(u => u.NormalizedEmail == emailSosp).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));

        var risposte = new List<(HttpStatusCode, string)>();
        foreach (var (id, pw) in new[] { ("nessuno.qui", Accesso.Password), (username, "password-sbagliata-1"), (email, "password-sbagliata-1"),
                                          (nomePendente, Accesso.Password), (nomeSosp, Accesso.Password), ("nessuno@esempio.it", Accesso.Password), ("", ""), (new string('x', 5000), new string('y', 5000)) })
        {
            var r = await Login(NewClient(), id, pw);
            Assert.False(r.Headers.Contains("Set-Cookie"));
            risposte.Add((r.StatusCode, await r.Content.ReadAsStringAsync()));
        }
        Assert.All(risposte, r => Assert.Equal(HttpStatusCode.Unauthorized, r.Item1));
        Assert.Single(risposte.Select(r => r.Item2).Distinct());
        Assert.Equal("""{"error":"invalid_credentials"}""", risposte[0].Item2);
    }

    [Fact]
    public async Task Un_utente_sconosciuto_costa_come_uno_che_sbaglia_la_password()
    {
        var (_, username) = await Account("tm");
        var c = NewClient();
        await Login(c, username, "sbagliata-lunga-1"); await Login(c, "sconosciuto.x", "sbagliata-lunga-1");      // a caldo
        static async Task<double> Misura(Func<Task> f) { var sw = Stopwatch.StartNew(); for (var i = 0; i < 6; i++) await f(); return sw.Elapsed.TotalMilliseconds / 6; }
        // l'utente sbagliato è fra i primi 9 tentativi: non si ferma. Si usa un utente nuovo per ogni giro.
        var noto = await Misura(() => Login(c, username, "sbagliata-lunga-1"));
        var ignoto = await Misura(() => Login(c, "sconosciuto.y", "sbagliata-lunga-1"));
        Assert.InRange(ignoto / noto, 0.6, 1.7);
        Assert.True(ignoto > 20, $"un accesso di un utente sconosciuto è troppo veloce ({ignoto:F1} ms): non fa il lavoro dell'hash");
    }

    [Fact]
    public async Task Dopo_10_password_sbagliate_quel_client_si_ferma_senza_toccare_l_account_e_scade_da_solo()
    {
        var (email, username) = await Account("bl");
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        using var f = ConOrologio(clock);
        var c = NewClient(f);
        for (var i = 0; i < 10; i++) Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, username, $"sbagliata-numero-{i}")).StatusCode);
        // ora anche la password giusta è rifiutata, con la stessa risposta
        var bloccato = await Login(c, username);
        Assert.Equal(HttpStatusCode.Unauthorized, bloccato.StatusCode);
        Assert.Equal("""{"error":"invalid_credentials"}""", await bloccato.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, email)).StatusCode);
        await using (var db = _pg.NewDb())
        {
            var u = await db.Users.SingleAsync(x => x.NormalizedEmail == email);
            Assert.Null(u.LockedUntil); Assert.NotNull(u.PasswordHash); Assert.Equal(username, u.Username);        // l'account degli altri resta aperto
        }
        clock.Now += AuthService.LockDuration + TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.OK, (await Login(c, username)).StatusCode);                                     // scaduto: si entra
        await using var db2 = _pg.NewDb();
        Assert.Equal(0, (await db2.Users.SingleAsync(x => x.NormalizedEmail == email)).FailedLoginCount);
    }

    [Fact]
    public async Task Gli_errori_sparsi_fermano_l_account_e_durante_il_blocco_non_lo_allungano()
    {
        var (email, username) = await Account("sp");
        await using (var db = _pg.NewDb())
            await db.Users.Where(x => x.NormalizedEmail == email).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.FailedLoginCount, AuthService.MaxFailedLogins - 1).SetProperty(x => x.FailedLoginWindowStart, DateTimeOffset.UtcNow));
        var c = NewClient();
        await Login(c, username, "sbagliata-numero-ultima");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, username)).StatusCode);
        DateTimeOffset? fino;
        await using (var db = _pg.NewDb()) fino = (await db.Users.SingleAsync(x => x.NormalizedEmail == email)).LockedUntil;
        Assert.NotNull(fino);
        await Login(c, username, "sbagliata-numero-ancora");
        await using (var db = _pg.NewDb())
        {
            Assert.Equal(fino, (await db.Users.SingleAsync(x => x.NormalizedEmail == email)).LockedUntil);
            await db.Users.Where(x => x.NormalizedEmail == email).ExecuteUpdateAsync(s => s.SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddSeconds(-1)));
        }
        Assert.Equal(HttpStatusCode.OK, (await Login(c, username)).StatusCode);
    }

    [Fact]
    public async Task Il_blocco_dell_account_non_vale_per_chi_e_gia_entrato_da_quell_indirizzo_e_non_ridà_tentativi()
    {
        var (email, username) = await Account("noto");
        var casa = NewClient();
        casa.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.10");
        Assert.Equal(HttpStatusCode.OK, (await Login(casa, username)).StatusCode);
        await using (var db = _pg.NewDb())
            await db.Users.Where(x => x.NormalizedEmail == email).ExecuteUpdateAsync(s => s.SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(15)));
        var fuori = NewClient();
        fuori.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.20");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(fuori, username)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(casa, username)).StatusCode);
        await using (var db = _pg.NewDb()) Assert.NotNull((await db.Users.SingleAsync(x => x.NormalizedEmail == email)).LockedUntil);
        // la soglia per indirizzo vale anche per chi è riconosciuto, e anche durante il blocco dell'account
        for (var i = 0; i < 10; i++) await Login(casa, username, $"sbagliata-numero-{i}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(casa, username)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pochi_indirizzi_non_esauriscono_la_posta_di_tutti(bool moduli)
    {
        var budget = new Limbas.Api.MailBudget(new ConfigurationBuilder().Build(), TimeProvider.System);
        bool Take(string client) => moduli ? budget.TryForms(client) : budget.TryRegistration(client);
        for (var client = 0; client < 10; client++)
            for (var i = 0; i < 50; i++) Take($"198.51.100.{client}");
        Assert.True(Take("198.51.100.200"));
    }

    [Fact]
    public async Task Nove_errori_non_fermano_niente_e_la_finestra_di_15_minuti_riparte()
    {
        var (_, username) = await Account("fi");
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        using var f = ConOrologio(clock);
        var c = NewClient(f);
        for (var i = 0; i < 9; i++) await Login(c, username, $"sbagliata-numero-{i}");
        Assert.Equal(HttpStatusCode.OK, (await Login(c, username)).StatusCode);                                     // il nono non ferma
        for (var i = 0; i < 9; i++) await Login(c, username, $"sbagliata-numero-{i}");
        clock.Now += AuthService.FailedLoginWindow + TimeSpan.FromMinutes(1);                                       // la finestra è vecchia: si ricomincia da uno
        for (var i = 0; i < 5; i++) await Login(c, username, $"sbagliata-numero-{i}");
        Assert.Equal(HttpStatusCode.OK, (await Login(c, username)).StatusCode);
    }

    private WebApplicationFactory<Program> ConOrologio(TimeProvider clock) =>
        _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton(clock)));

    [Fact]
    public async Task Il_limite_per_ip_sull_accesso_con_password_risponde_429()
    {
        using var limitata = Factory(new() { ["RateLimits:AuthPerHour"] = "1000", ["RateLimits:LoginPerHour"] = "3" });
        var c = NewClient(limitata);
        var codici = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++) codici.Add((await Login(c, "chiunque", "una-password-qualunque")).StatusCode);
        Assert.Equal(3, codici.Count(x => x == HttpStatusCode.Unauthorized));
        Assert.Equal(2, codici.Count(x => x == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task Il_limite_per_ip_sulle_rotte_che_mandano_email_risponde_429()
    {
        using var limitata = Factory(new() { ["RateLimits:AuthPerHour"] = "3" });
        var c = NewClient(limitata);
        var codici = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++) codici.Add((await Register(c, Email("r"))).StatusCode);
        codici.Add((await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = Email("r") })).StatusCode);
        Assert.Equal(3, codici.Count(x => x == HttpStatusCode.Accepted));
        Assert.Equal(2, codici.Count(x => x == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task Il_tetto_globale_sulla_posta_ferma_le_registrazioni_e_non_tocca_la_password_dimenticata()
    {
        using var limitata = Factory(new() { ["RateLimits:AuthPerHour"] = "1000", ["RateLimits:MailPerHour"] = "2" });
        var c = NewClient(limitata);
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, Email("g"))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, Email("g"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Register(c, Email("g"))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = Email("g") })).StatusCode);
    }

    private static object Scrivici() => new { nome = "Maria", cognome = "Pinna", email = "maria.pinna@esempio.it", motivo = "altro", messaggio = "Un messaggio di prova.", sito = "" };

    [Fact]
    public async Task Esaurire_il_tetto_dei_moduli_non_toglie_posta_a_registrazione_e_password_dimenticata()
    {
        using var f = Factory(new() { ["RateLimits:AuthPerHour"] = "1000", ["RateLimits:FormMailPerHour"] = "1", ["RateLimits:MailPerHour"] = "5", ["RateLimits:ContactPerHour"] = "1000" });
        using var f2 = f.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IContactMailSender>(new ContactMailCatcher())));
        var c = NewClient(f2);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/contact", Scrivici())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.PostAsJsonAsync("/v1/contact", Scrivici())).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, Email("m"))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = Email("m") })).StatusCode);
    }

    [Fact]
    public async Task Esaurire_il_tetto_dell_accesso_non_blocca_i_moduli()
    {
        using var f = Factory(new() { ["RateLimits:AuthPerHour"] = "1000", ["RateLimits:MailPerHour"] = "1", ["RateLimits:FormMailPerHour"] = "5", ["RateLimits:ContactPerHour"] = "1000" });
        using var f2 = f.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IContactMailSender>(new ContactMailCatcher())));
        var c = NewClient(f2);
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, Email("m"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Register(c, Email("m"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/contact", Scrivici())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/contact", Scrivici())).StatusCode);
    }

    [Fact]
    public async Task Il_cookie_di_sessione_e_httponly_samesite_lax_e_dopo_l_uscita_non_vale()
    {
        var (_, username) = await Account("ck");
        var c = NewClient();
        var res = await Login(c, username);
        var cookie = res.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("limbas_session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        var corpo = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("pbkdf2", corpo); Assert.DoesNotContain(Accesso.Password, corpo);
        Assert.DoesNotContain("pbkdf2", await (await c.GetAsync("/v1/me")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/v1/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Le_rotte_nuove_rifiutano_le_richieste_senza_l_Origin_giusto()
    {
        var c = _factory.CreateClient();
        var altro = _factory.CreateClient(); altro.DefaultRequestHeaders.Add("Origin", "http://sito-cattivo.example");
        foreach (var client in new[] { c, altro })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/v1/auth/register", Reg(Email()))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/v1/auth/login", new { identifier = "x", password = "y" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/v1/auth/password/forgot", new { email = Email() })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/v1/auth/password/reset", new { token = "x", password = "y" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/v1/me/password", new { current = "x", @new = "y" })).StatusCode);
        }
    }

    // ---- password dimenticata ------------------------------------------------------------------

    [Fact]
    public async Task La_password_dimenticata_risponde_uguale_e_manda_solo_a_chi_ha_un_account_confermato()
    {
        var (email, username) = await Account("fg");
        var c = NewClient();
        var prima = _mail.Sent.Count;
        var vero = await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = email.ToUpperInvariant() });
        var inesistente = await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = Email("nessuno") });
        await _factory.PostaFatta();
        var pendente = Email("pen"); await Register(c, pendente);
        var dopoReg = _mail.Sent.Count;
        var nonConfermato = await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = pendente });
        await _factory.PostaFatta();
        Assert.Equal(vero.StatusCode, inesistente.StatusCode);
        Assert.Equal(await vero.Content.ReadAsStringAsync(), await inesistente.Content.ReadAsStringAsync());
        Assert.Equal(await vero.Content.ReadAsStringAsync(), await nonConfermato.Content.ReadAsStringAsync());
        Assert.Equal(1, _mail.Sent.Skip(prima).Count(m => m.To == email));
        Assert.Equal(dopoReg, _mail.Sent.Count);                                          // né all'inesistente né al non confermato
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email = "no" })).StatusCode);
        Assert.Matches(@"^http://limbas\.localhost/entra/nuova-password/\?token=lnk_[A-Za-z0-9_\-]+$", LinkLine(email));
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), username)).StatusCode);   // chiederlo non cambia niente
    }

    [Fact]
    public async Task Se_la_mail_della_nuova_password_non_parte_il_link_non_resta()
    {
        var (email, _) = await Account("nm");
        using var f = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IEmailSender>(new FailingSender())));
        Assert.Equal(HttpStatusCode.Accepted, (await NewClient(f).PostAsJsonAsync("/v1/auth/password/forgot", new { email })).StatusCode);
        await f.PostaFatta();
        await using var db = _pg.NewDb();
        Assert.False(await db.LoginTokens.AnyAsync(t => t.Purpose == TokenPurposes.ResetPassword && db.Users.Any(u => u.Id == t.UserId && u.NormalizedEmail == email)));
    }

    [Fact]
    public async Task La_nuova_password_chiude_tutte_le_sessioni_e_il_link_vale_una_volta()
    {
        var (email, username) = await Account("rs");
        var uno = NewClient(); var due = NewClient();
        await Login(uno, username); await Login(due, email);
        Assert.Equal(HttpStatusCode.OK, (await uno.GetAsync("/v1/me")).StatusCode);

        await NewClient().PostAsJsonAsync("/v1/auth/password/forgot", new { email });
        await _factory.PostaFatta();
        var token = Accesso.TokenDi(_mail, email, "/entra/nuova-password/");
        var nuova = "la-nuova-password-lunga";
        var res = await NewClient().PostAsJsonAsync("/v1/auth/password/reset", new { token, password = nuova });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.False(res.Headers.Contains("Set-Cookie"));                                  // non apre una sessione: si entra con la nuova password
        Assert.Equal(HttpStatusCode.Unauthorized, (await uno.GetAsync("/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await due.GetAsync("/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await NewClient().PostAsJsonAsync("/v1/auth/password/reset", new { token, password = "ancora-un-altra-lunga" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewClient(), username)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), username, nuova)).StatusCode);
    }

    [Fact]
    public async Task Una_password_non_valida_non_brucia_il_link_e_la_nuova_password_sblocca_l_account()
    {
        var (email, username) = await Account("rb");
        var c = NewClient();
        for (var i = 0; i < 10; i++) await Login(c, username, $"sbagliata-numero-{i}");
        await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email });
        await _factory.PostaFatta();
        var token = Accesso.TokenDi(_mail, email, "/entra/nuova-password/");
        foreach (var (pw, codice) in new[] { ("corta", "password_too_short"), ("password1234", "password_too_common"), (username, "password_like_identity"), (email, "password_like_identity") })
        {
            var r = await c.PostAsJsonAsync("/v1/auth/password/reset", new { token, password = pw });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
            Assert.Contains(codice, await r.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/auth/password/reset", new { token, password = "una-password-davvero-nuova" })).StatusCode);   // il link c'era ancora
        Assert.Equal(HttpStatusCode.OK, (await Login(c, username, "una-password-davvero-nuova")).StatusCode);                                                     // e il blocco non c'è più
    }

    [Fact]
    public async Task Chi_non_ha_una_password_la_imposta_dallo_stesso_link()
    {
        var email = Email("np");
        await using (var db = _pg.NewDb())
        {
            db.Users.Add(new User { Id = Guid.NewGuid(), Email = email, CreatedAt = DateTimeOffset.UtcNow, EmailConfirmedAt = DateTimeOffset.UtcNow });    // un account d'una volta: nessuna password, nessun username
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewClient(), email)).StatusCode);
        var c = NewClient();
        await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email });
        await _factory.PostaFatta();
        var token = Accesso.TokenDi(_mail, email, "/entra/nuova-password/");
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/auth/password/reset", new { token, password = Accesso.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(c, email)).StatusCode);
        Assert.True((await J(await c.GetAsync("/v1/me"))).GetProperty("hasPassword").GetBoolean());
    }

    // ---- profilo ------------------------------------------------------------------------------------

    [Fact]
    public async Task Il_cambio_password_dal_profilo_chiede_l_attuale_e_chiude_le_altre_sessioni()
    {
        var (_, username) = await Account("cp");
        var qui = NewClient(); var altrove = NewClient();
        await Login(qui, username); await Login(altrove, username);
        Assert.Equal(HttpStatusCode.Forbidden, (await qui.PostAsJsonAsync("/v1/me/password", new { current = "non-e-quella-1", @new = "una-password-nuova-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await qui.PostAsJsonAsync("/v1/me/password", new { current = Accesso.Password, @new = "corta" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await qui.PostAsJsonAsync("/v1/me/password", new { current = Accesso.Password, @new = "una-password-nuova-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await qui.GetAsync("/v1/me")).StatusCode);                 // questa sessione resta
        Assert.Equal(HttpStatusCode.Unauthorized, (await altrove.GetAsync("/v1/me")).StatusCode);   // le altre no
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewClient(), username)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(NewClient(), username, "una-password-nuova-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().PostAsJsonAsync("/v1/me/password", new { current = "x", @new = "y" })).StatusCode);
    }

    [Fact]
    public async Task Chi_si_registra_ha_il_consenso_e_completa_il_profilo_con_il_solo_soprannome()
    {
        var c = NewClient();
        var username = await Accesso.EntraAsync(c, _mail, Email("pf"));
        var res = await c.PutAsJsonAsync("/v1/me", new { nickname = "Maria S.", showName = true, acceptTerms = false, over14 = false });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var me = await J(res);
        Assert.True(me.GetProperty("profileComplete").GetBoolean());
        Assert.Equal(username, me.GetProperty("username").GetString());
        // lo username non si cambia da qui
        var altro = await c.PutAsJsonAsync("/v1/me", new { nickname = "Maria S.", showName = true, acceptTerms = true, over14 = true, username = "un.altro.nome" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, altro.StatusCode);
        Assert.Contains("username_fixed", await altro.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = "Maria S.", showName = true, acceptTerms = true, over14 = true, username })).StatusCode);   // lo stesso va bene
    }

    [Fact]
    public async Task Un_account_senza_username_puo_sceglierlo_dopo_ed_e_unico()
    {
        var (_, preso) = await Account("pr");
        var email = Email("so");
        var uid = Guid.NewGuid();
        await using (var db = _pg.NewDb()) { db.Users.Add(new User { Id = uid, Email = email, CreatedAt = DateTimeOffset.UtcNow, EmailConfirmedAt = DateTimeOffset.UtcNow }); await db.SaveChangesAsync(); }
        // la sessione di un account esterno: senza passare dal flusso, la si apre con il servizio
        var c = NewClient();
        string sessione;
        using (var scope = _factory.Services.CreateScope())
            sessione = await scope.ServiceProvider.GetRequiredService<AuthService>().OpenSessionAsync(uid, DateTimeOffset.UtcNow, default);
        c.DefaultRequestHeaders.Add("Cookie", "limbas_session=" + sessione);
        var senza = await c.PutAsJsonAsync("/v1/me", new { nickname = "Esterno", showName = true, acceptTerms = true, over14 = true });
        Assert.Equal(HttpStatusCode.OK, senza.StatusCode);                       // lo username non è obbligatorio: serve solo a chi vuole una password
        Assert.Null((await J(senza)).GetProperty("username").GetString());
        var doppio = await c.PutAsJsonAsync("/v1/me", new { nickname = "Esterno", showName = true, acceptTerms = true, over14 = true, username = preso.ToUpperInvariant() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, doppio.StatusCode);
        Assert.Contains("username_taken", await doppio.Content.ReadAsStringAsync());
        var ok = await c.PutAsJsonAsync("/v1/me", new { nickname = "Esterno", showName = true, acceptTerms = true, over14 = true, username = "Esterno.Nuovo" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("esterno.nuovo", (await J(ok)).GetProperty("username").GetString());
    }

    [Fact]
    public async Task Cancellare_l_account_toglie_username_e_password()
    {
        var (email, username) = await Account("de");
        var c = NewClient();
        await Login(c, username);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(x => x.NormalizedEmail == email).Select(x => x.Id).SingleAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/v1/me")).StatusCode);
        var u = await db.Users.SingleAsync(x => x.Id == id);
        Assert.Null(u.Username); Assert.Null(u.PasswordHash);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(NewClient(), username)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await Register(NewClient(), Email("riuso"), username)).StatusCode);   // lo username si libera
    }

    // ---- pulizia ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Le_registrazioni_non_confermate_dopo_24_ore_spariscono_con_username_e_password()
    {
        var pendente = Email("cl"); var username = Accesso.NuovoUsername();
        await Register(NewClient(), pendente, username);
        var (confermato, _) = await Account("cl2");
        await using var db = _pg.NewDb();
        await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow, default);
        Assert.True(await db.Users.AnyAsync(u => u.NormalizedEmail == pendente));            // troppo presto
        await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddHours(25), default);
        Assert.False(await db.Users.AnyAsync(u => u.NormalizedEmail == pendente));
        Assert.False(await db.Users.AnyAsync(u => u.Username == username));
        Assert.True(await db.Users.AnyAsync(u => u.NormalizedEmail == confermato));          // chi ha confermato resta
        Assert.Equal(HttpStatusCode.Accepted, (await Register(NewClient(), Email("cl3"), username)).StatusCode);
    }
}
