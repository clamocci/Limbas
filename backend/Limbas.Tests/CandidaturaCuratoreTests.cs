// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Application;
using Limbas.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Limbas.Tests;

/// <summary>«Diventa curatore»: la candidatura (una email al gestore, come Contatti) e l'elenco pubblico delle lingue senza curatori.</summary>
[Collection("pg")]
public class CandidaturaCuratoreTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private static readonly string[] Tutte = ["algherese", "nuorese", "sdc", "sdn", "src", "sro", "tabarchino"];
    private readonly PostgresFixture _pg;
    private readonly ContactMailCatcher _mail = new();
    private readonly LogCatcher _log = new();
    private readonly WebApplicationFactory<Program> _factory;

    public CandidaturaCuratoreTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin,
                ["RateLimits:CuratorApplicationPerHour"] = "1000", ["Contact:Recipient"] = "posta@esempio.it", ["Public:CacheSeconds"] = "0",
            }));
            b.ConfigureServices(s =>
            {
                s.AddSingleton<IContactMailSender>(_mail);
                s.AddLogging(l => l.AddProvider(_log));
            });
        });
    }

    public void Dispose() => _factory.Dispose();

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static object Valida(Action<Dictionary<string, object?>>? cambia = null)
    {
        var d = new Dictionary<string, object?>
        {
            ["nome"] = "Giovanna", ["cognome"] = "Piga", ["email"] = "giovanna.piga@esempio.it", ["lingue"] = new[] { "sdn", "sdc" },
            ["paese"] = "Tempio Pausania", ["perche"] = "Perché la mia lingua non si perda.", ["esperienza"] = "La parlo in famiglia e la scrivo da vent'anni.", ["sito"] = "",
        };
        cambia?.Invoke(d);
        return d;
    }
    private Task<HttpResponseMessage> Invia(object corpo) => NewClient().PostAsJsonAsync("/v1/curator-applications", corpo);

    private Guid NuovoUtente(string email, params string[] lingueCurate)
    {
        using var db = _pg.NewDb();
        var u = new User { Id = Guid.NewGuid(), Email = email, CreatedAt = DateTimeOffset.UtcNow };
        db.Users.Add(u);
        foreach (var l in lingueCurate) db.Curators.Add(new Curator { UserId = u.Id, LanguageCode = l });
        db.SaveChanges();
        return u.Id;
    }

    [Fact]
    public async Task Una_candidatura_valida_parte_al_destinatario_con_tutti_i_campi_e_Reply_To()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida())).StatusCode);
        var m = Assert.Single(_mail.Sent);
        Assert.Equal("posta@esempio.it", m.To);
        Assert.Equal("giovanna.piga@esempio.it", m.ReplyTo);
        Assert.Equal("[Limbas] Candidatura curatore — Giovanna Piga", m.Subject);
        Assert.Contains("Nome: Giovanna", m.Body);
        Assert.Contains("Cognome: Piga", m.Body);
        Assert.Contains("Email: giovanna.piga@esempio.it", m.Body);
        Assert.Contains("Lingue: Gallurese, Sassarese", m.Body);
        Assert.Contains("Paese: Tempio Pausania (" + Comuni.Find("Tempio Pausania")!.Province + ")", m.Body);
        Assert.Contains("Account con questa email: no", m.Body);
        Assert.Contains("Perché la mia lingua non si perda.", m.Body);
        Assert.Contains("La parlo in famiglia e la scrivo da vent'anni.", m.Body);
    }

    [Fact]
    public async Task Il_paese_e_facoltativo_e_non_deve_combaciare_con_le_lingue()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => d["paese"] = ""))).StatusCode);
        Assert.Contains("Paese: (non indicato)", _mail.Sent[^1].Body);
        // Nuoro è nuorese, la lingua scelta è il tabarchino: va bene lo stesso.
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => { d["paese"] = "Nuoro"; d["lingue"] = new[] { "tabarchino" }; }))).StatusCode);
        Assert.Equal(2, _mail.Sent.Count);
    }

    [Fact]
    public async Task Chi_ha_gia_un_account_curatore_lo_dice_il_testo_per_l_amministratore()
    {
        NuovoUtente("gia.curatore@esempio.it", "nuorese");
        NuovoUtente("solo.account@esempio.it");
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => d["email"] = "Gia.Curatore@esempio.it"))).StatusCode);
        Assert.Contains("GIÀ CURATORE di Sardo nuorese", _mail.Sent[^1].Body);
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => d["email"] = "solo.account@esempio.it"))).StatusCode);
        Assert.Contains("sì, non è ancora curatore", _mail.Sent[^1].Body);
    }

    [Theory]
    [InlineData("nome", "", "nome_invalid")]
    [InlineData("cognome", "  ", "cognome_invalid")]
    [InlineData("email", "non-una-email", "email_invalid")]
    [InlineData("paese", "Atlantide", "paese_invalid")]
    [InlineData("perche", "troppo corto", "perche_invalid")]
    [InlineData("esperienza", "", "esperienza_invalid")]
    public async Task Un_campo_non_valido_e_rifiutato_con_400_per_campo_e_non_parte_niente(string campo, string valore, string atteso)
    {
        var r = await Invia(Valida(d => d[campo] = valore));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_application", j.GetProperty("error").GetString());
        Assert.Contains(atteso, j.GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Le_lingue_sono_obbligatorie_e_solo_fra_le_sette()
    {
        foreach (var lingue in new[] { Array.Empty<string>(), ["klingon"], ["sdn", "klingon"] })
        {
            var r = await Invia(Valida(d => d["lingue"] = lingue));
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("lingue_invalid", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(new { })).StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Tutti_i_campi_sbagliati_si_segnalano_insieme()
    {
        var r = await Invia(new { nome = "", cognome = "", email = "x", lingue = Array.Empty<string>(), perche = "", esperienza = "" });
        var errori = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(["nome_invalid", "cognome_invalid", "email_invalid", "lingue_invalid", "perche_invalid", "esperienza_invalid"], errori);
    }

    [Fact]
    public async Task I_tetti_di_lunghezza_valgono_ai_limiti_esatti()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valida(d => d["nome"] = new string('a', 81)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valida(d => d["perche"] = new string('a', 2001)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valida(d => d["esperienza"] = new string('a', 3001)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valida(d => d["perche"] = new string('a', 19)))).StatusCode);
        Assert.Empty(_mail.Sent);
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => { d["perche"] = new string('a', 2000); d["esperienza"] = new string('b', 3000); d["nome"] = new string('n', 80); }))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => { d["perche"] = new string('a', 20); d["esperienza"] = new string('b', 20); }))).StatusCode);
    }

    [Theory]
    [InlineData("nome", "Giovanna\r\nBcc: spia@esempio.it")]
    [InlineData("cognome", "Piga\u2028Bcc: spia@esempio.it")]
    [InlineData("email", "g@esempio.it\r\nBcc: spia@esempio.it")]
    public async Task Un_a_capo_in_un_campo_dell_intestazione_non_passa_mai(string campo, string valore)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valida(d => d[campo] = valore))).StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Il_campo_trappola_pieno_risponde_204_senza_inviare()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => d["sito"] = "http://spam.example"))).StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Se_la_posta_non_parte_la_risposta_e_503_e_niente_finisce_nei_log()
    {
        _mail.Works = false;
        var r = await Invia(Valida(d => { d["nome"] = "Zefirina"; d["perche"] = "Segreto-della-candidatura-12345"; d["email"] = "zefirina.riservata@esempio.it"; }));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        _mail.Works = true;
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => { d["nome"] = "Zefirina"; d["perche"] = "Segreto-della-candidatura-12345"; d["email"] = "zefirina.riservata@esempio.it"; }))).StatusCode);
        string[] righe;
        lock (_log.Lines) righe = [.. _log.Lines];
        Assert.Contains(righe, l => l.Contains("Candidatura da curatore non inviata"));
        Assert.Contains(righe, l => l.Contains("Candidatura da curatore inviata"));
        Assert.DoesNotContain(righe, l => l.Contains("Zefirina") || l.Contains("Segreto-della-candidatura") || l.Contains("riservata@"));
    }

    [Fact]
    public async Task Senza_Origin_del_sito_e_con_un_corpo_troppo_grande_la_scrittura_e_rifiutata()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _factory.CreateClient().PostAsJsonAsync("/v1/curator-applications", Valida())).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Invia(Valida(d => d["esperienza"] = new string('a', 50 * 1024)))).StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Nell_oggetto_non_arrivano_caratteri_di_formato_e_un_nome_fatto_solo_di_quelli_non_vale()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valida(d => { d["nome"] = "Gio\u202Evanna\u200B"; d["cognome"] = "\u2066Piga"; }))).StatusCode);
        var m = Assert.Single(_mail.Sent);
        Assert.Equal("[Limbas] Candidatura curatore — Giovanna Piga", m.Subject);
        Assert.DoesNotContain(m.Subject, c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valida(d => d["cognome"] = "\u200B"))).StatusCode);
        Assert.Single(_mail.Sent);
    }

    [Fact]
    public async Task Il_tetto_dei_moduli_e_proprio_e_non_dipende_da_quello_dell_accesso()
    {
        using var f = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimits:FormMailPerHour"] = "1", ["RateLimits:MailPerHour"] = "1000" })));
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/curator-applications", Valida())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.PostAsJsonAsync("/v1/curator-applications", Valida())).StatusCode);
        Assert.Single(_mail.Sent);
    }

    [Fact]
    public async Task Il_limite_per_IP_rifiuta_con_429()
    {
        using var stretta = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimits:CuratorApplicationPerHour"] = "2" })));
        var c = stretta.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/curator-applications", Valida())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/curator-applications", Valida())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.PostAsJsonAsync("/v1/curator-applications", Valida())).StatusCode);
    }

    // ---- /v1/public/languages-needing-curators --------------------------------------------------

    private async Task<string[]> SenzaCuratori() =>
        (await NewClient().GetFromJsonAsync<JsonElement>("/v1/public/languages-needing-curators")).GetProperty("languages").EnumerateArray().Select(e => e.GetString()!).Order().ToArray();

    [Fact]
    public async Task Le_lingue_senza_curatori_escono_solo_come_codici_e_un_curatore_attivo_le_toglie()
    {
        // Il database è condiviso con gli altri test: si guardano solo le differenze causate dai propri curatori, mai si cancellano quelli altrui.
        var prima = await SenzaCuratori();
        var lingua = prima.FirstOrDefault() ?? "sdn";
        Guid? proprio = null;
        try
        {
            proprio = NuovoUtente("attivo." + Guid.NewGuid().ToString("N")[..6] + "@esempio.it", lingua);
            Assert.DoesNotContain(lingua, await SenzaCuratori());
            Assert.All(await SenzaCuratori(), c => Assert.Contains(c, Tutte));

            // Un curatore sospeso non copre la lingua (se un altro la copre già, resta coperta: conta solo che il proprio non la copra).
            using (var db = _pg.NewDb()) await db.Users.Where(u => u.Id == proprio).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
            Assert.Equal(prima.Contains(lingua), (await SenzaCuratori()).Contains(lingua));
        }
        finally
        {
            if (proprio is { } id)
            {
                using var db = _pg.NewDb();
                await db.Curators.Where(c => c.UserId == id).ExecuteDeleteAsync();
                await db.Users.Where(u => u.Id == id).ExecuteDeleteAsync();
            }
        }
        Assert.Equal(prima, await SenzaCuratori());
    }

    [Fact]
    public async Task L_elenco_e_anonimo_senza_nomi_email_o_conteggi()
    {
        var email = "riservato." + Guid.NewGuid().ToString("N")[..6] + "@esempio.it";
        NuovoUtente(email, "sdn");
        var r = await NewClient().GetAsync("/v1/public/languages-needing-curators");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var testo = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("riservato", testo);
        Assert.DoesNotContain("@", testo);
        var j = JsonDocument.Parse(testo).RootElement;
        Assert.Equal(JsonValueKind.Object, j.ValueKind);
        Assert.Single(j.EnumerateObject());
        Assert.All(j.GetProperty("languages").EnumerateArray(), e => Assert.Equal(JsonValueKind.String, e.ValueKind));
        Assert.Contains("max-age", r.Headers.CacheControl?.ToString());
    }
}
