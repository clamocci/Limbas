// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

public class CapturingEmailSender : IEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];
    public Task SendAsync(string to, string subject, string textBody, CancellationToken ct)
    {
        lock (Sent) Sent.Add((to, subject, textBody));
        return Task.CompletedTask;
    }
}

[Collection("pg")]
public class TranslateApiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _slug = "t" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _token = ProjectTokens.Generate();
    private readonly Guid _projectId = Guid.NewGuid();

    public TranslateApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString,
                ["Web:BaseUrl"] = Origin,
                ["RateLimits:AuthPerHour"] = "1000",
            }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _projectId, Slug = _slug, Name = "Prova", UploadTokenHash = ProjectTokens.Hash(_token) });
        db.SaveChanges();
    }

    public void Dispose() => _factory.Dispose();

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient NewClient(bool withOrigin = true)
    {
        var c = _factory.CreateClient();       // gestisce i cookie come un browser
        if (withOrigin) c.DefaultRequestHeaders.Add("Origin", Origin);
        return c;
    }

    private static object U(string text, string section, int priority, params string[] keys) => new
    {
        text, context = "", section, note = "nota", priority, keys = keys.Select(k => new { app = "x", key = k }).ToArray(),
    };

    private async Task Load(params object[] units)
    {
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var res = await c.PutAsJsonAsync($"/v1/projects/{_slug}/source", new { sourceRevision = "r", units, existing = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private string EmailFor(string tag) => $"{tag}.{Guid.NewGuid():N}@esempio.it";

    /// <summary>Chiede il link, lo legge dalla posta e lo conferma: ritorna un client già entrato.</summary>
    private async Task<(HttpClient Client, string Email)> SignIn(string tag = "u", bool complete = true, string? nickname = null, bool showName = true)
    {
        var email = EmailFor(tag);
        var c = NewClient();
        Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsJsonAsync("/v1/auth/link", new { email })).StatusCode);
        var body = _mail.Sent.Last(m => m.To == email).Body;
        var token = Regex.Match(body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        Assert.NotEmpty(token);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);
        if (complete)
        {
            var res = await c.PutAsJsonAsync("/v1/me", new { nickname = nickname ?? $"{tag}-{Guid.NewGuid():N}"[..12], showName, acceptTerms = true, over14 = true });
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }
        return (c, email);
    }

    private async Task<JsonElement> Next(HttpClient c, string lang = "sdc", string? section = null) =>
        await J(await c.GetAsync($"/v1/projects/{_slug}/next?language={lang}" + (section is null ? "" : $"&section={section}")));

    private async Task<HttpResponseMessage> Propose(HttpClient c, string unitId, string text, string lang = "sdc") =>
        await c.PostAsJsonAsync($"/v1/units/{unitId}/proposals", new { language = lang, text });

    private async Task<Guid> UnitIdByKey(string key)
    {
        await using var db = _pg.NewDb();
        return await db.UnitKeys.Where(k => k.ProjectId == _projectId && k.Key == key).Select(k => k.UnitId).SingleAsync();
    }

    // ---- accesso --------------------------------------------------------------------------

    [Fact]
    public async Task Il_link_risponde_sempre_allo_stesso_modo_che_l_email_esista_o_no()
    {
        var c = NewClient();
        var nuovo = await c.PostAsJsonAsync("/v1/auth/link", new { email = EmailFor("a") });
        var email = EmailFor("b");
        await c.PostAsJsonAsync("/v1/auth/link", new { email });
        var esistente = await c.PostAsJsonAsync("/v1/auth/link", new { email = email.ToUpperInvariant() });   // maiuscole: stesso utente
        Assert.Equal(nuovo.StatusCode, esistente.StatusCode);
        Assert.Equal(await nuovo.Content.ReadAsStringAsync(), await esistente.Content.ReadAsStringAsync());
        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.Users.CountAsync(u => u.NormalizedEmail == email));
    }

    [Fact]
    public async Task Un_indirizzo_non_valido_da_400()
    {
        var c = NewClient();
        foreach (var e in new[] { "", "senza-chiocciola", "a@", "  ", null })
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/v1/auth/link", new { email = e })).StatusCode);
    }

    [Fact]
    public async Task Sul_database_resta_solo_l_hash_del_link_e_dura_30_minuti()
    {
        var email = EmailFor("h");
        await NewClient().PostAsJsonAsync("/v1/auth/link", new { email });
        var token = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        await using var db = _pg.NewDb();
        var t = await db.LoginTokens.SingleAsync(x => x.UserId == db.Users.Single(u => u.NormalizedEmail == email).Id);
        Assert.NotEqual(token, t.TokenHash);
        Assert.DoesNotContain(token, t.TokenHash);
        Assert.InRange((t.ExpiresAt - DateTimeOffset.UtcNow).TotalMinutes, 29, 30.1);
        Assert.Contains("/entra/?token=", _mail.Sent.Last(m => m.To == email).Body);
    }

    private string LinkLine(string email) =>
        _mail.Sent.Last(m => m.To == email).Body.Split('\n').Single(l => l.Contains("/entra/?token=")).Trim();

    [Fact]
    public async Task Un_next_valido_finisce_nel_link_codificato()
    {
        var email = EmailFor("n");
        await NewClient().PostAsJsonAsync("/v1/auth/link", new { email, next = "/parole/parola/?lingua=sdc" });
        var link = LinkLine(email);
        Assert.Matches(@"^http://limbas\.localhost/entra/\?token=lnk_[A-Za-z0-9_\-]+&next=%2Fparole%2Fparola%2F%3Flingua%3Dsdc$", link);
    }

    [Fact]
    public async Task Un_next_malevolo_si_ignora_e_il_link_resta_come_prima()
    {
        foreach (var next in new[] { "//sito-cattivo.example", "/\\sito-cattivo.example", "https://sito-cattivo.example/", "javascript:alert(1)",
                                     "/a\u0000b", "/a\nb", "parole/", "/" + new string('a', 512) })
        {
            var email = EmailFor("m");
            Assert.Equal(HttpStatusCode.Accepted, (await NewClient().PostAsJsonAsync("/v1/auth/link", new { email, next })).StatusCode);
            Assert.Matches(@"^http://limbas\.localhost/entra/\?token=lnk_[A-Za-z0-9_\-]+$", LinkLine(email));
        }
    }

    [Fact]
    public async Task Senza_next_il_link_e_come_prima()
    {
        var email = EmailFor("s");
        await NewClient().PostAsJsonAsync("/v1/auth/link", new { email });
        Assert.Matches(@"^http://limbas\.localhost/entra/\?token=lnk_[A-Za-z0-9_\-]+$", LinkLine(email));
    }

    [Fact]
    public async Task Il_link_si_usa_una_volta_sola_e_non_dopo_la_scadenza()
    {
        var email = EmailFor("o");
        var c = NewClient();
        await c.PostAsJsonAsync("/v1/auth/link", new { email });
        var token = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await NewClient().PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);

        await NewClient().PostAsJsonAsync("/v1/auth/link", new { email });
        var scaduto = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        await using (var db = _pg.NewDb())
            await db.LoginTokens.Where(t => t.TokenHash == ProjectTokens.Hash(scaduto)).ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.BadRequest, (await NewClient().PostAsJsonAsync("/v1/auth/confirm", new { token = scaduto })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await NewClient().PostAsJsonAsync("/v1/auth/confirm", new { token = "lnk_inventato" })).StatusCode);
    }

    [Fact]
    public async Task Due_conferme_insieme_aprono_una_sola_sessione()
    {
        var email = EmailFor("d");
        await NewClient().PostAsJsonAsync("/v1/auth/link", new { email });
        var token = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        var risultati = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => NewClient().PostAsJsonAsync("/v1/auth/confirm", new { token })));
        Assert.Equal(1, risultati.Count(r => r.StatusCode == HttpStatusCode.OK));
    }

    [Fact]
    public async Task Il_cookie_e_httponly_samesite_lax_con_path_radice_e_la_sessione_si_chiude()
    {
        var email = EmailFor("k");
        var c = NewClient();
        await c.PostAsJsonAsync("/v1/auth/link", new { email });
        var token = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        var res = await c.PostAsJsonAsync("/v1/auth/confirm", new { token });
        var cookie = res.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("limbas_session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync("/v1/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Le_scritture_senza_l_origin_giusto_sono_rifiutate()
    {
        var (c, _) = await SignIn("og");
        Assert.Equal(HttpStatusCode.Forbidden, (await NewClient(withOrigin: false).PostAsync("/v1/auth/logout", null)).StatusCode);
        var altro = NewClient(withOrigin: false);
        altro.DefaultRequestHeaders.Add("Origin", "http://sito-cattivo.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await altro.PostAsJsonAsync("/v1/auth/link", new { email = EmailFor("x") })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/v1/me")).StatusCode);       // le letture non la richiedono
    }

    [Fact]
    public async Task Troppi_link_dallo_stesso_indirizzo_non_mandano_altre_email_ma_rispondono_uguale()
    {
        var email = EmailFor("t");
        var c = NewClient();
        for (var i = 0; i < 8; i++) Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsJsonAsync("/v1/auth/link", new { email })).StatusCode);
        Assert.Equal(5, _mail.Sent.Count(m => m.To == email));
    }

    [Fact]
    public async Task Il_limite_per_ip_sull_accesso_risponde_429()
    {
        using var limitata = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "3" }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        var c = limitata.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        var codici = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++) codici.Add((await c.PostAsJsonAsync("/v1/auth/link", new { email = EmailFor("r") })).StatusCode);
        Assert.Equal(3, codici.Count(x => x == HttpStatusCode.Accepted));
        Assert.Equal(2, codici.Count(x => x == HttpStatusCode.TooManyRequests));
    }

    // ---- profilo --------------------------------------------------------------------------

    [Fact]
    public async Task Senza_profilo_completo_non_si_propone_e_il_profilo_chiede_consenso_ed_eta()
    {
        await Load(U("Ciao", "Home", 1, "A"));
        var (c, _) = await SignIn("p", complete: false);
        var me = await J(await c.GetAsync("/v1/me"));
        Assert.False(me.GetProperty("profileComplete").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await Propose(c, (await UnitIdByKey("A")).ToString(), "[ESEMPIO] Ciao")).StatusCode);

        var senza = await c.PutAsJsonAsync("/v1/me", new { nickname = "Maria S.", showName = true, acceptTerms = false, over14 = false });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, senza.StatusCode);
        var err = (await J(senza)).GetProperty("errors").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("terms_required", err);
        Assert.Contains("age_required", err);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PutAsJsonAsync("/v1/me", new { nickname = "<b>x</b>", showName = true, acceptTerms = true, over14 = true })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PutAsJsonAsync("/v1/me", new { nickname = "x", showName = true, acceptTerms = true, over14 = true })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = "Maria S.", showName = true, acceptTerms = true, over14 = true })).StatusCode);
        Assert.True((await J(await c.GetAsync("/v1/me"))).GetProperty("profileComplete").GetBoolean());
        await using var db = _pg.NewDb();
        var u = await db.Users.SingleAsync(x => x.Nickname == "Maria S.");
        Assert.NotNull(u.ConsentAt);
        Assert.False(string.IsNullOrEmpty(u.ConsentVersion));            // data e versione del consenso
    }

    [Fact]
    public async Task Senza_sessione_le_rotte_riservate_rispondono_401()
    {
        var c = NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me/proposals")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync($"/v1/projects/{_slug}/next?language=sdc")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync($"/v1/units/{Guid.NewGuid()}/proposals", new { language = "sdc", text = "x" })).StatusCode);
    }

    // ---- proposte -------------------------------------------------------------------------

    [Fact]
    public async Task Si_propone_e_il_testo_e_controllato_come_in_4()
    {
        await Load(U("Ciao {{name}}", "Home", 1, "HELLO"), U("Leggi <b>novità</b>", "Home", 1, "NEWS"));
        var (c, _) = await SignIn("pr");
        var hello = (await UnitIdByKey("HELLO")).ToString();

        var ok = await Propose(c, hello, "[ESEMPIO] Ciao {{name}}");
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);

        var senzaSegnaposto = await Propose(c, hello, "[ESEMPIO] Ciao");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, senzaSegnaposto.StatusCode);
        Assert.Contains("placeholders_mismatch", (await J(senzaSegnaposto)).GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Propose(c, (await UnitIdByKey("NEWS")).ToString(), "[ESEMPIO] <script>x</script>")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Propose(c, hello, "Ciao {{name}}")).StatusCode);      // uguale all'italiano
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Propose(c, hello, " [ESEMPIO] {{name}}")).StatusCode);   // spazio iniziale
    }

    [Fact]
    public async Task Una_proposta_doppia_da_409_e_una_lingua_chiusa_da_403()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (c, _) = await SignIn("dup");
        var (c2, _) = await SignIn("dup2");
        var id = (await UnitIdByKey("A")).ToString();
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, id, "[ESEMPIO] uno")).StatusCode);
        var dup = await Propose(c2, id, "[ESEMPIO] uno");
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.NotNull((await J(dup)).GetProperty("proposalId").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Propose(c, id, "[ESEMPIO] uno", lang: "src")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Propose(c, id, "[ESEMPIO] uno", lang: "zzz")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Propose(c, Guid.NewGuid().ToString(), "[ESEMPIO] x")).StatusCode);
    }

    [Fact]
    public async Task L_autore_ritira_finche_e_in_attesa_e_si_tiene_la_storia()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (c, _) = await SignIn("w");
        var (altro, _) = await SignIn("w2");
        var id = (await UnitIdByKey("A")).ToString();
        var pid = (await J(await Propose(c, id, "[ESEMPIO] uno"))).GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.Conflict, (await altro.PostAsync($"/v1/proposals/{pid}/withdraw", null)).StatusCode);   // non è sua
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"/v1/proposals/{pid}/withdraw", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync($"/v1/proposals/{pid}/withdraw", null)).StatusCode);       // già ritirata
        await using var db = _pg.NewDb();
        Assert.Equal(2, await db.ProposalEvents.CountAsync(e => e.ProposalId == Guid.Parse(pid!)));       // nata + ritirata
    }

    [Fact]
    public async Task Si_sostiene_la_proposta_di_un_altro_una_volta_sola_e_non_la_propria()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (autore, _) = await SignIn("s1");
        var (lettore, _) = await SignIn("s2");
        var pid = (await J(await Propose(autore, (await UnitIdByKey("A")).ToString(), "[ESEMPIO] uno"))).GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.Forbidden, (await autore.PostAsync($"/v1/proposals/{pid}/support", null)).StatusCode);
        Assert.Equal(1, (await J(await lettore.PostAsync($"/v1/proposals/{pid}/support", null))).GetProperty("supports").GetInt32());
        Assert.Equal(1, (await J(await lettore.PostAsync($"/v1/proposals/{pid}/support", null))).GetProperty("supports").GetInt32());   // idempotente
        Assert.Equal(0, (await J(await lettore.DeleteAsync($"/v1/proposals/{pid}/support"))).GetProperty("supports").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await lettore.PostAsync($"/v1/proposals/{Guid.NewGuid()}/support", null)).StatusCode);
    }

    // ---- una frase alla volta ----------------------------------------------------------------

    [Fact]
    public async Task La_prossima_frase_segue_la_priorita_e_si_puo_filtrare_per_sezione()
    {
        await Load(U("Bassa", "Menu", 1, "B"), U("Alta", "Home", 100, "A"), U("Media", "Home", 50, "M"));
        var (c, _) = await SignIn("n");
        Assert.Equal("Alta", (await Next(c)).GetProperty("unit").GetProperty("text").GetString());
        Assert.Equal("Bassa", (await Next(c, section: "Menu")).GetProperty("unit").GetProperty("text").GetString());
        var primo = await Next(c);
        Assert.Equal(3, primo.GetProperty("remaining").GetInt32());
        Assert.Equal("nota", primo.GetProperty("unit").GetProperty("note").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"/v1/projects/{_slug}/next?language=src")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/v1/projects/{_slug}/next?language=zzz")).StatusCode);
    }

    [Fact]
    public async Task Saltare_passa_alla_successiva_e_finite_le_altre_si_ripropongono_le_saltate()
    {
        await Load(U("Alta", "Home", 100, "A"), U("Bassa", "Home", 1, "B"));
        var (c, _) = await SignIn("sk");
        var a = (await Next(c)).GetProperty("unit").GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync($"/v1/units/{a}/skip", new { language = "sdc" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync($"/v1/units/{a}/skip", new { language = "sdc" })).StatusCode);   // idempotente
        var b = await Next(c);
        Assert.Equal("Bassa", b.GetProperty("unit").GetProperty("text").GetString());
        await c.PostAsJsonAsync($"/v1/units/{b.GetProperty("unit").GetProperty("id").GetString()}/skip", new { language = "sdc" });

        var ripetuta = await Next(c);
        Assert.Equal("Alta", ripetuta.GetProperty("unit").GetProperty("text").GetString());
        Assert.True(ripetuta.GetProperty("repeatedSkipped").GetBoolean());
    }

    [Fact]
    public async Task Chi_ha_gia_proposto_non_rivede_la_frase_e_le_proposte_altrui_si_vedono_con_i_sostegni()
    {
        await Load(U("Uno", "Home", 10, "A"), U("Due", "Home", 5, "B"));
        var (autore, _) = await SignIn("v1");
        var (altro, _) = await SignIn("v2");
        var (terzo, _) = await SignIn("v3");
        var a = (await UnitIdByKey("A")).ToString();
        var pid = (await J(await Propose(autore, a, "[ESEMPIO] uno"))).GetProperty("id").GetString();

        Assert.Equal("Due", (await Next(autore)).GetProperty("unit").GetProperty("text").GetString());      // la sua è già proposta
        Assert.Equal("Uno", (await Next(terzo)).GetProperty("unit").GetProperty("text").GetString());
        await terzo.PostAsync($"/v1/proposals/{pid}/support", null);                                         // «Va bene così»
        Assert.Equal("Due", (await Next(terzo)).GetProperty("unit").GetProperty("text").GetString());      // D12: la frase non gli torna

        var vista = await Next(altro);
        Assert.Equal("Uno", vista.GetProperty("unit").GetProperty("text").GetString());
        var prop = vista.GetProperty("proposals").EnumerateArray().Single();
        Assert.Equal("[ESEMPIO] uno", prop.GetProperty("text").GetString());
        Assert.Equal(1, prop.GetProperty("supports").GetInt32());
        Assert.False(prop.GetProperty("supportedByMe").GetBoolean());
        Assert.False(prop.TryGetProperty("author", out _));      // l'autore non si vede nella pagina
    }

    [Fact]
    public async Task Le_frasi_gia_approvate_non_si_propongono_e_quando_finiscono_lo_dice()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (c, _) = await SignIn("f");
        var unit = await UnitIdByKey("A");
        await using (var db = _pg.NewDb())
        {
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] uno", Origin = ProposalOrigin.Import, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var fine = await Next(c);
        Assert.True(fine.GetProperty("finished").GetBoolean());
        Assert.Equal(JsonValueKind.Null, fine.GetProperty("unit").ValueKind);
    }

    [Fact]
    public async Task Il_giro_porta_il_nome_della_categoria_dove_compare_e_il_limite()
    {
        await using (var db = _pg.NewDb())
        {
            db.ProjectSections.Add(new ProjectSection { Id = Guid.NewGuid(), ProjectId = _projectId, Name = "Chat", DisplayName = "Chat: i messaggi", Priority = 10 });
            await db.SaveChangesAsync();
        }
        var c0 = _factory.CreateClient();
        c0.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var put = await c0.PutAsJsonAsync($"/v1/projects/{_slug}/source?section=Chat", new
        {
            sourceRevision = "r", existing = Array.Empty<object>(),
            units = new[] { new { text = "Invia", context = "", section = "Chat", note = "nota", priority = 1, screen = "una conversazione, in basso a destra", maxLength = (int?)10, keys = new[] { new { app = "x", key = "CHAT.SEND" } } } },
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var (c, _) = await SignIn("cat");
        var unit = (await Next(c, section: "Chat")).GetProperty("unit");
        Assert.Equal("Chat: i messaggi", unit.GetProperty("sectionName").GetString());
        Assert.Equal("una conversazione, in basso a destra", unit.GetProperty("screen").GetString());
        Assert.Equal(10, unit.GetProperty("maxLength").GetInt32());
    }

    [Fact]
    public async Task Una_categoria_senza_frasi_non_e_finita_e_il_server_risponde_non_trovata()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (c, _) = await SignIn("nf");
        var res = await c.GetAsync($"/v1/projects/{_slug}/next?language=sdc&section=Spesa");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("section_not_found", (await J(res)).GetProperty("error").GetString());
        Assert.False((await Next(c, section: "Home")).GetProperty("finished").GetBoolean());
    }

    // ---- avanzamento ----------------------------------------------------------------------

    [Fact]
    public async Task L_avanzamento_e_pubblico_e_conta_per_lingua_e_sezione()
    {
        await Load(U("Uno", "Home", 1, "A"), U("Due", "Home", 1, "B"), U("Tre", "Menu", 1, "C"));
        var nick = "Maria " + Guid.NewGuid().ToString("N")[..6];
        var (c, _) = await SignIn("pg", nickname: nick);
        await Propose(c, (await UnitIdByKey("B")).ToString(), "[ESEMPIO] due");
        await using (var db = _pg.NewDb())
        {
            var autore = await db.Users.SingleAsync(u => u.Nickname == nick);
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = await UnitIdByKey("A"), LanguageCode = "sdc", Text = "[ESEMPIO] uno", AuthorId = autore.Id, Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var res = await J(await _factory.CreateClient().GetAsync($"/v1/projects/{_slug}/progress"));       // senza sessione
        var sdc = res.GetProperty("languages").EnumerateArray().Single(l => l.GetProperty("code").GetString() == "sdc");
        Assert.True(sdc.GetProperty("open").GetBoolean());
        Assert.Equal(3, sdc.GetProperty("total").GetInt32());
        Assert.Equal(1, sdc.GetProperty("approved").GetInt32());
        Assert.Equal(1, sdc.GetProperty("pending").GetInt32());
        var home = sdc.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Home");
        Assert.Equal(2, home.GetProperty("total").GetInt32());
        Assert.Equal(1, home.GetProperty("approved").GetInt32());
        Assert.Equal([nick], sdc.GetProperty("contributors").EnumerateArray().Select(e => e.GetString()));
        Assert.DoesNotContain("@", res.GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await _factory.CreateClient().GetAsync("/v1/projects/non-esiste/progress")).StatusCode);
    }

    // ---- I miei contributi -----------------------------------------------------------------

    [Fact]
    public async Task I_miei_contributi_mostrano_ogni_stato_e_il_motivo_del_rifiuto()
    {
        await Load(U("Uno", "Home", 1, "A"), U("Due", "Home", 1, "B"), U("Tre", "Home", 1, "C"), U("Quattro", "Home", 1, "D"));
        var (c, _) = await SignIn("mc");
        var ids = new Dictionary<string, Guid>();
        foreach (var k in new[] { "A", "B", "C", "D" })
        {
            var unit = await UnitIdByKey(k);
            var pid = Guid.Parse((await J(await Propose(c, unit.ToString(), $"[ESEMPIO] {k}"))).GetProperty("id").GetString()!);
            ids[k] = pid;
        }
        await using (var db = _pg.NewDb())
        {
            await db.Proposals.Where(p => p.Id == ids["B"]).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Rejected).SetProperty(p => p.RejectionReason, "Grafia non corretta"));
            await db.Proposals.Where(p => p.Id == ids["C"]).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Superseded));
            await db.Proposals.Where(p => p.Id == ids["D"]).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Superseded));
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = await UnitIdByKey("D"), LanguageCode = "sdc", Text = "[ESEMPIO] D corretta", OriginalProposalId = ids["D"], Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow });
            await db.Proposals.Where(p => p.Id == ids["A"]).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Approved));
            await db.SaveChangesAsync();
        }
        var lista = (await J(await c.GetAsync("/v1/me/proposals"))).EnumerateArray().ToList();
        string Stato(string testo) => lista.Single(p => p.GetProperty("text").GetString() == testo).GetProperty("status").GetString()!;
        Assert.Equal("approved", Stato("[ESEMPIO] A"));
        Assert.Equal("rejected", Stato("[ESEMPIO] B"));
        Assert.Equal("superseded", Stato("[ESEMPIO] C"));
        Assert.Equal("approved_corrected", Stato("[ESEMPIO] D"));
        Assert.Equal("[ESEMPIO] D corretta", lista.Single(p => p.GetProperty("text").GetString() == "[ESEMPIO] D").GetProperty("correctedText").GetString());
        Assert.Equal("Grafia non corretta", lista.Single(p => p.GetProperty("text").GetString() == "[ESEMPIO] B").GetProperty("rejectionReason").GetString());
    }

    [Fact]
    public async Task Togliere_il_proprio_nome_dopo_l_approvazione_lo_toglie_dai_ringraziamenti_ma_non_la_frase()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (c, _) = await SignIn("hn", nickname: "Gianni");
        var pid = Guid.Parse((await J(await Propose(c, (await UnitIdByKey("A")).ToString(), "[ESEMPIO] uno"))).GetProperty("id").GetString()!);
        await using (var db = _pg.NewDb()) await db.Proposals.Where(p => p.Id == pid).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Approved));
        var cat = _factory.CreateClient();
        Assert.Equal(["Gianni"], (await J(await cat.GetAsync($"/v1/catalogs/{_slug}/sdc/latest"))).GetProperty("contributors").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"/v1/proposals/{pid}/hide-name", null)).StatusCode);
        var dopo = await J(await cat.GetAsync($"/v1/catalogs/{_slug}/sdc/latest"));
        Assert.Empty(dopo.GetProperty("contributors").EnumerateArray());
        Assert.Equal("[ESEMPIO] uno", dopo.GetProperty("entries").GetProperty("x").GetProperty("A").GetString());
    }

    [Fact]
    public async Task Chi_cancella_l_account_diventa_anonimo_e_le_frasi_approvate_restano()
    {
        await Load(U("Uno", "Home", 1, "A"), U("Due", "Home", 1, "B"));
        var (c, email) = await SignIn("del", nickname: "Elena");
        var a = Guid.Parse((await J(await Propose(c, (await UnitIdByKey("A")).ToString(), "[ESEMPIO] uno"))).GetProperty("id").GetString()!);
        await Propose(c, (await UnitIdByKey("B")).ToString(), "[ESEMPIO] due");
        await using (var db = _pg.NewDb()) await db.Proposals.Where(p => p.Id == a).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Approved));

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);        // sessione chiusa
        await using var db2 = _pg.NewDb();
        Assert.False(await db2.Users.AnyAsync(u => u.NormalizedEmail == email));
        Assert.False(await db2.Users.AnyAsync(u => u.Nickname == "Elena"));
        Assert.Equal(ProposalStatus.Approved, (await db2.Proposals.SingleAsync(p => p.Id == a)).Status);     // la frase resta
        Assert.Equal(1, await db2.Proposals.CountAsync(p => p.Text == "[ESEMPIO] due" && p.Status == ProposalStatus.Withdrawn));
        var cat = await J(await _factory.CreateClient().GetAsync($"/v1/catalogs/{_slug}/sdc/latest"));
        Assert.Equal("[ESEMPIO] uno", cat.GetProperty("entries").GetProperty("x").GetProperty("A").GetString());
        Assert.Empty(cat.GetProperty("contributors").EnumerateArray());
    }

    [Fact]
    public async Task Un_utente_sospeso_non_entra_e_la_sua_sessione_smette_di_valere()
    {
        var (c, email) = await SignIn("sosp");
        await using (var db = _pg.NewDb()) await db.Users.Where(u => u.NormalizedEmail == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
        var before = _mail.Sent.Count;
        await NewClient().PostAsJsonAsync("/v1/auth/link", new { email });
        Assert.Equal(before, _mail.Sent.Count);              // nessuna email, stessa risposta
    }

    [Fact]
    public async Task Finite_le_frasi_nuove_le_saltate_tornano_a_rotazione_dalla_meno_recente()
    {
        await Load(U("Alta", "Home", 100, "A"), U("Media", "Home", 50, "M"), U("Bassa", "Home", 1, "B"));
        var (c, _) = await SignIn("rot");
        async Task<string> Salta()
        {
            var n = await Next(c);
            var testo = n.GetProperty("unit").GetProperty("text").GetString()!;
            await c.PostAsJsonAsync($"/v1/units/{n.GetProperty("unit").GetProperty("id").GetString()}/skip", new { language = "sdc" });
            return testo;
        }
        Assert.Equal(["Alta", "Media", "Bassa"], new[] { await Salta(), await Salta(), await Salta() });
        // ora sono tutte saltate: tornano nello stesso ordine e, saltandole ancora, girano senza fermarsi su una sola
        var giro = new List<string>();
        for (var i = 0; i < 6; i++) giro.Add(await Salta());
        Assert.Equal(["Alta", "Media", "Bassa", "Alta", "Media", "Bassa"], giro);
        Assert.True((await Next(c)).GetProperty("repeatedSkipped").GetBoolean());
    }

    [Fact]
    public async Task Una_traduzione_troppo_lunga_si_rifiuta_con_422()
    {
        await Load(U("Ciao", "Home", 1, "A"));
        var (c, _) = await SignIn("lung");
        var res = await Propose(c, (await UnitIdByKey("A")).ToString(), new string('x', TextRules.MaxLength("Ciao") + 1));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Contains("too_long", (await J(res)).GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Saltare_o_sostenere_in_una_lingua_chiusa_non_si_puo()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (c, _) = await SignIn("chiusa");
        var id = await UnitIdByKey("A");
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/v1/units/{id}/skip", new { language = "src" })).StatusCode);
        var (altro, _) = await SignIn("chiusa2");
        var pid = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            db.Proposals.Add(new Proposal { Id = pid, UnitId = id, LanguageCode = "src", Text = "[ESEMPIO] uno", Origin = ProposalOrigin.Import, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await altro.PostAsync($"/v1/proposals/{pid}/support", null)).StatusCode);
    }

    [Fact]
    public async Task L_indirizzo_si_conferma_con_il_primo_link_e_la_pulizia_toglie_chi_non_ha_mai_confermato()
    {
        var mai = EmailFor("mai");
        await NewClient().PostAsJsonAsync("/v1/auth/link", new { email = mai });          // chiede il link ma non lo usa
        var (_, entrato) = await SignIn("ok");
        await using var db = _pg.NewDb();
        Assert.Null((await db.Users.SingleAsync(u => u.NormalizedEmail == mai)).EmailConfirmedAt);
        Assert.NotNull((await db.Users.SingleAsync(u => u.NormalizedEmail == entrato)).EmailConfirmedAt);

        await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow, default);                   // troppo presto: resta
        Assert.True(await db.Users.AnyAsync(u => u.NormalizedEmail == mai));
        await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddHours(25), default);      // dopo 24 ore sparisce
        Assert.False(await db.Users.AnyAsync(u => u.NormalizedEmail == mai));
        Assert.True(await db.Users.AnyAsync(u => u.NormalizedEmail == entrato));          // chi è entrato resta
    }

    [Fact]
    public async Task La_pulizia_toglie_sessioni_e_link_scaduti()
    {
        var (c, email) = await SignIn("pul");
        await using var db = _pg.NewDb();
        var uid = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        Assert.True(await db.Sessions.AnyAsync(s => s.UserId == uid));
        await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddDays(40), default);
        Assert.False(await db.Sessions.AnyAsync(s => s.UserId == uid));
        Assert.False(await db.LoginTokens.AnyAsync(t => t.UserId == uid));
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task Cancellare_l_account_scrive_la_storia_del_ritiro()
    {
        await Load(U("Uno", "Home", 1, "A"));
        var (c, _) = await SignIn("sto");
        var pid = Guid.Parse((await J(await Propose(c, (await UnitIdByKey("A")).ToString(), "[ESEMPIO] uno"))).GetProperty("id").GetString()!);
        await c.DeleteAsync("/v1/me");
        await using var db = _pg.NewDb();
        Assert.Equal(2, await db.ProposalEvents.CountAsync(e => e.ProposalId == pid));
        Assert.Contains(await db.ProposalEvents.Where(e => e.ProposalId == pid).ToListAsync(), e => e.ToStatus == ProposalStatus.Withdrawn);
    }
}
