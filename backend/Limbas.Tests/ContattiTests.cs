// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Limbas.Tests;

/// <summary>La posta del modulo di contatto, in memoria: tiene i messaggi e può fingere un guasto.</summary>
public sealed class ContactMailCatcher : IContactMailSender
{
    public List<(string To, string Subject, string Body, string ReplyTo)> Sent { get; } = [];
    public bool Works { get; set; } = true;
    public Task<bool> SendWithReplyToAsync(string to, string subject, string textBody, string replyTo, CancellationToken ct)
    {
        if (!Works) return Task.FromResult(false);
        lock (Sent) Sent.Add((to, subject, textBody, replyTo));
        return Task.FromResult(true);
    }
}

/// <summary>Tutto ciò che l'applicazione scrive nei log, per controllare che il modulo non ci lasci niente di chi scrive.</summary>
public sealed class LogCatcher : ILoggerProvider
{
    public List<string> Lines { get; } = [];
    public ILogger CreateLogger(string categoryName) => new L(this);
    public void Dispose() { }
    private sealed class L(LogCatcher o) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        { lock (o.Lines) o.Lines.Add(formatter(state, exception)); }
    }
}

[Collection("pg")]
public class ContattiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly ContactMailCatcher _mail = new();
    private readonly LogCatcher _log = new();
    private readonly WebApplicationFactory<Program> _factory;

    public ContattiTests(PostgresFixture pg)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin,
                ["RateLimits:ContactPerHour"] = "1000", ["Contact:Recipient"] = "posta@esempio.it",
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
    private static object Valido(Action<Dictionary<string, object?>>? cambia = null)
    {
        var d = new Dictionary<string, object?>
        {
            ["nome"] = "Maria", ["cognome"] = "Pinna", ["email"] = "maria.pinna@esempio.it", ["motivo"] = "collaborare",
            ["messaggio"] = "Vorrei registrare le voci del mio paese.", ["sito"] = "",
        };
        cambia?.Invoke(d);
        return d;
    }
    private Task<HttpResponseMessage> Invia(object corpo) => NewClient().PostAsJsonAsync("/v1/contact", corpo);

    [Fact]
    public async Task Il_tetto_globale_sulla_posta_rifiuta_con_429_anche_da_un_altro_IP()
    {
        using var limitata = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimits:FormMailPerHour"] = "1" })));
        var c = limitata.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/contact", Valido())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.PostAsJsonAsync("/v1/contact", Valido())).StatusCode);
        Assert.Single(_mail.Sent);
    }

    [Fact]
    public async Task Un_indirizzo_che_MimeKit_rifiuta_da_400_e_non_manda_niente()
    {
        var r = await Invia(Valido(d => d["email"] = "a..b@esempio.it"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Nell_oggetto_non_arrivano_caratteri_di_formato_e_un_nome_fatto_solo_di_quelli_non_vale()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => { d["nome"] = "Ma\u202Eria\u200B"; d["cognome"] = "\u2066Pinna"; }))).StatusCode);
        var m = Assert.Single(_mail.Sent);
        Assert.Equal("[Limbas] Voglio collaborare (scuole, associazioni, enti) — Maria Pinna", m.Subject);
        Assert.DoesNotContain(m.Subject, c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valido(d => d["nome"] = "\u200B\u202E"))).StatusCode);
        Assert.Single(_mail.Sent);
    }

    [Fact]
    public async Task Un_messaggio_valido_parte_al_destinatario_con_Reply_To_oggetto_e_corpo()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido())).StatusCode);
        var m = Assert.Single(_mail.Sent);
        Assert.Equal("posta@esempio.it", m.To);
        Assert.Equal("maria.pinna@esempio.it", m.ReplyTo);
        Assert.Equal("[Limbas] Voglio collaborare (scuole, associazioni, enti) — Maria Pinna", m.Subject);
        Assert.Contains("Nome: Maria", m.Body);
        Assert.Contains("Cognome: Pinna", m.Body);
        Assert.Contains("Email: maria.pinna@esempio.it", m.Body);
        Assert.Contains("Motivo: Voglio collaborare (scuole, associazioni, enti)", m.Body);
        Assert.Contains("Vorrei registrare le voci del mio paese.", m.Body);
    }

    [Theory]
    [InlineData("informazioni", "Informazioni su Limbas")]
    [InlineData("collaborare", "Voglio collaborare (scuole, associazioni, enti)")]
    [InlineData("errore", "Segnalare un errore")]
    [InlineData("dati-licenze", "Dati e licenze")]
    [InlineData("stampa", "Stampa e comunicazione")]
    [InlineData("altro", "Altro")]
    public async Task Ogni_motivo_dell_elenco_ha_la_sua_etichetta_nella_email(string valore, string etichetta)
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => d["motivo"] = valore))).StatusCode);
        Assert.Contains($"] {etichetta} — ", Assert.Single(_mail.Sent).Subject);
    }

    [Theory]
    [InlineData("nome", "", "nome_invalid")]
    [InlineData("nome", "   ", "nome_invalid")]
    [InlineData("cognome", "", "cognome_invalid")]
    [InlineData("email", "non-una-email", "email_invalid")]
    [InlineData("email", "", "email_invalid")]
    [InlineData("motivo", "", "motivo_invalid")]
    [InlineData("motivo", "Voglio collaborare (scuole, associazioni, enti)", "motivo_invalid")]     // vale il valore stabile, non l'etichetta
    [InlineData("motivo", "sconosciuto", "motivo_invalid")]
    [InlineData("messaggio", "corto", "messaggio_invalid")]
    [InlineData("messaggio", "", "messaggio_invalid")]
    public async Task Un_campo_non_valido_e_rifiutato_con_400_e_non_parte_niente(string campo, string valore, string atteso)
    {
        var r = await Invia(Valido(d => d[campo] = valore));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_contact", j.GetProperty("error").GetString());
        Assert.Contains(atteso, j.GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task I_campi_mancanti_e_i_tetti_di_lunghezza_sono_rifiutati()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valido(d => d["nome"] = new string('a', 81)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valido(d => d["cognome"] = new string('a', 81)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valido(d => d["email"] = new string('a', 250) + "@esempio.it"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valido(d => d["messaggio"] = new string('a', 3001)))).StatusCode);
        Assert.Empty(_mail.Sent);
        // ai limiti esatti si passa
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => { d["nome"] = new string('a', 80); d["messaggio"] = new string('b', 3000); }))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => d["messaggio"] = new string('b', 10)))).StatusCode);
        Assert.Equal(2, _mail.Sent.Count);
    }

    [Theory]
    [InlineData("nome", "Maria\r\nBcc: spia@esempio.it")]
    [InlineData("nome", "Maria\nBcc: spia@esempio.it")]
    [InlineData("cognome", "Pinna\rBcc: spia@esempio.it")]
    [InlineData("cognome", "Pinna\u2028Bcc: spia@esempio.it")]
    [InlineData("email", "maria@esempio.it\r\nBcc: spia@esempio.it")]
    [InlineData("email", "maria@esempio.it\nBcc:spia@esempio.it")]
    public async Task Un_a_capo_in_un_campo_dell_intestazione_non_passa_mai(string campo, string valore)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Invia(Valido(d => d[campo] = valore))).StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Gli_a_capo_del_messaggio_restano_nel_corpo_e_mai_nell_oggetto()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => d["messaggio"] = "Prima riga.\r\nSeconda riga.\n\nTerza."))).StatusCode);
        var m = Assert.Single(_mail.Sent);
        Assert.Contains("Prima riga.\nSeconda riga.\n\nTerza.", m.Body);
        Assert.DoesNotContain('\n', m.Subject);
    }

    [Fact]
    public async Task Il_campo_trappola_pieno_risponde_204_senza_inviare()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => d["sito"] = "http://spam.example"))).StatusCode);
        Assert.Empty(_mail.Sent);
        // Anche se il resto è sbagliato: per chi è un programma sembra andata bene.
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => { d["sito"] = "x"; d["email"] = "no"; }))).StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Se_la_posta_non_parte_la_risposta_e_503_mai_un_ok_finto()
    {
        _mail.Works = false;
        var r = await Invia(Valido());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("mail_failed", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Nome_email_e_messaggio_non_finiscono_mai_nei_log()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Invia(Valido(d => { d["nome"] = "Zefirina"; d["messaggio"] = "Segreto-del-messaggio-12345"; d["email"] = "zefirina.riservata@esempio.it"; }))).StatusCode);
        _mail.Works = false;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Invia(Valido(d => { d["nome"] = "Zefirina"; d["messaggio"] = "Segreto-del-messaggio-12345"; d["email"] = "zefirina.riservata@esempio.it"; }))).StatusCode);
        string[] righe;
        lock (_log.Lines) righe = [.. _log.Lines];
        Assert.Contains(righe, l => l.Contains("Messaggio di contatto inviato"));
        Assert.Contains(righe, l => l.Contains("Messaggio di contatto non inviato"));
        Assert.DoesNotContain(righe, l => l.Contains("Zefirina") || l.Contains("Segreto-del-messaggio") || l.Contains("riservata@"));
    }

    [Fact]
    public async Task Senza_Origin_del_sito_la_scrittura_e_rifiutata()
    {
        var r = await _factory.CreateClient().PostAsJsonAsync("/v1/contact", Valido());
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Empty(_mail.Sent);
    }

    [Fact]
    public async Task Un_corpo_oltre_il_tetto_e_rifiutato_con_413()
    {
        var r = await Invia(Valido(d => d["messaggio"] = new string('a', 40 * 1024)));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
        Assert.Empty(_mail.Sent);
    }
}

[Collection("pg")]
public class ContattiFrequenzaTests : IDisposable
{
    private readonly ContactMailCatcher _mail = new();
    private readonly WebApplicationFactory<Program> _factory;

    public ContattiFrequenzaTests(PostgresFixture pg)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = "http://limbas.localhost",
            }));
            b.ConfigureServices(s => s.AddSingleton<IContactMailSender>(_mail));
        });
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Per_impostazione_predefinita_la_sesta_richiesta_dello_stesso_IP_in_un_ora_e_rifiutata_con_429()
    {
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", "http://limbas.localhost");
        var corpo = new { nome = "Maria", cognome = "Pinna", email = "maria@esempio.it", motivo = "altro", messaggio = "Un messaggio abbastanza lungo.", sito = "" };
        for (var i = 0; i < 15; i++) Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/contact", corpo)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.PostAsJsonAsync("/v1/contact", corpo)).StatusCode);
        Assert.Equal(15, _mail.Sent.Count);
    }
}
