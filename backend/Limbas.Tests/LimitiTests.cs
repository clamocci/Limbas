// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>
/// La cache dei test è spenta per tutti (come `Public:CacheSeconds` negli altri): chi dà il valore a mano la prova.
/// (Variabile d'ambiente: le configurazioni in memoria dei singoli test la sovrascrivono.)
/// </summary>
internal static class CacheSpentaNeiTest
{
    [ModuleInitializer]
    internal static void Init() => Environment.SetEnvironmentVariable("Public__CatalogCacheSeconds", "0");
}

/// <summary>Conta i comandi mandati al database.</summary>
public sealed class ContaComandi : DbCommandInterceptor
{
    private int _n;
    public int Totale => Volatile.Read(ref _n);
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    { Interlocked.Increment(ref _n); return base.ReaderExecutingAsync(command, eventData, result, ct); }
}

/// <summary>Corpi di richiesta con un tetto, catalogo e avanzamento pubblici in cache.</summary>
[Collection("pg")]
public class LimitiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly ContaComandi _comandi = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _slug = "t" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _token = ProjectTokens.Generate();
    private readonly Guid _projectId = Guid.NewGuid();

    public LimitiTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
                ["RateLimits:PublicPerMinute"] = "100000", ["Public:CatalogCacheSeconds"] = "60",
            }));
            b.ConfigureServices(s =>
            {
                s.AddSingleton<IEmailSender>(_mail);
                s.AddDbContext<LimbasDb>(o => o.AddInterceptors(_comandi));
            });
        });
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _projectId, Slug = _slug, Name = "Prova", UploadTokenHash = ProjectTokens.Hash(_token) });
        db.SaveChanges();
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending).ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
    }

    public void Dispose() => _factory.Dispose();

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private HttpClient Uploader() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static object U(string text, int priority, params string[] keys) => new
    { text, context = "", section = "Home", note = "nota", priority, keys = keys.Select(k => new { app = "x", key = k }).ToArray() };

    private async Task Load(params object[] units) =>
        Assert.Equal(HttpStatusCode.OK, (await Uploader().PutAsJsonAsync($"/v1/projects/{_slug}/source", new { sourceRevision = "r", units, existing = Array.Empty<object>() })).StatusCode);

    private async Task<(HttpClient Client, Guid UserId)> SignIn(string tag, string[]? curator = null)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await c.PostAsJsonAsync("/v1/auth/link", new { email });
        var token = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        foreach (var l in curator ?? []) db.Curators.Add(new Curator { UserId = id, LanguageCode = l });
        await db.SaveChangesAsync();
        return (c, id);
    }

    // ---- corpi di richiesta ---------------------------------------------------------------------

    [Fact]
    public async Task Un_corpo_da_cinque_megabyte_a_PUT_me_e_rifiutato_con_413()
    {
        var corpo = new StringContent("{\"nickname\":\"" + new string('a', 5 * 1024 * 1024) + "\"}", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await NewClient().PutAsync("/v1/me", corpo)).StatusCode);
        var (c, _) = await SignIn("grande");
        var corpo2 = new StringContent("{\"nickname\":\"" + new string('a', 5 * 1024 * 1024) + "\"}", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await c.PutAsync("/v1/me", corpo2)).StatusCode);
        // e un profilo normale passa
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = "piccolo-ok", showName = true, acceptTerms = true, over14 = true })).StatusCode);
    }

    [Fact]
    public async Task Le_rotte_dei_file_hanno_il_loro_tetto_e_il_resto_uno_basso()
    {
        // Il sorgente di Macondo: qualche megabyte è normale, otto no.
        await Load(U("Uno", 1, "A"));
        var tante = Enumerable.Range(0, 12_000).Select(i => U($"Frase numero {i} " + new string('x', 200), 1, $"K{i}")).ToArray();
        var grande = new { sourceRevision = "r2", units = tante, existing = Array.Empty<object>() };
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(grande).Length is > 2 * 1024 * 1024 and < 8 * 1024 * 1024);
        Assert.Equal(HttpStatusCode.OK, (await Uploader().PutAsJsonAsync($"/v1/projects/{_slug}/source?force=true", grande)).StatusCode);
        var enorme = new StringContent("{\"sourceRevision\":\"r3\",\"units\":[{\"text\":\"" + new string('x', 9 * 1024 * 1024) + "\"}]}", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Uploader().PutAsync($"/v1/projects/{_slug}/source", enorme)).StatusCode);
        // Altrove un megabyte è già troppo.
        var (c, _) = await SignIn("tetto");
        var unMega = new StringContent("{\"text\":\"" + new string('a', 1024 * 1024 + 10) + "\"}", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await c.PostAsync("/v1/reports", unMega)).StatusCode);
    }

    // ---- catalogo e avanzamento in cache --------------------------------------------------------

    private async Task<int> Comandi(Func<Task> chiamata) { var prima = _comandi.Totale; await chiamata(); return _comandi.Totale - prima; }

    [Fact]
    public async Task Il_catalogo_si_legge_dalla_cache_e_il_304_non_ricostruisce_niente()
    {
        await Load(U("Uno", 1, "A"));
        var client = _factory.CreateClient();
        var url = $"/v1/catalogs/{_slug}/sdc/latest";
        HttpResponseMessage? primo = null;
        Assert.True(await Comandi(async () => primo = await client.GetAsync(url)) > 0, "la prima richiesta legge dal database");
        var etag = primo!.Headers.ETag!.Tag;
        var corpoPrimo = await primo.Content.ReadAsStringAsync();
        HttpResponseMessage? secondo = null;
        Assert.Equal(0, await Comandi(async () => secondo = await client.GetAsync(url)));
        Assert.Equal(etag, secondo!.Headers.ETag!.Tag);
        Assert.Equal(corpoPrimo, await secondo.Content.ReadAsStringAsync());
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));
        HttpResponseMessage? terzo = null;
        Assert.Equal(0, await Comandi(async () => terzo = await client.SendAsync(req)));
        Assert.Equal(HttpStatusCode.NotModified, terzo!.StatusCode);
        // un nome che non esiste non entra mai in cache e resta 404
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/catalogs/{_slug}-no/sdc/latest")).StatusCode);
    }

    [Fact]
    public async Task L_avanzamento_si_legge_dalla_cache()
    {
        await Load(U("Uno", 1, "A"));
        var client = _factory.CreateClient();
        var url = $"/v1/projects/{_slug}/progress";
        Assert.True(await Comandi(async () => Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(url)).StatusCode)) > 0);
        string? uno = null, due = null;
        Assert.Equal(0, await Comandi(async () => { uno = await (await client.GetAsync(url)).Content.ReadAsStringAsync(); due = await (await client.GetAsync(url)).Content.ReadAsStringAsync(); }));
        Assert.Equal(uno, due);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/projects/non-esiste-davvero/progress")).StatusCode);
    }

    [Fact]
    public async Task Dopo_un_approvazione_catalogo_e_avanzamento_si_rifanno()
    {
        await Load(U("Uno", 1, "A"));
        var client = _factory.CreateClient();
        var url = $"/v1/catalogs/{_slug}/sdc/latest";
        var prima = await J(await client.GetAsync(url));
        var avanzamentoPrima = await (await client.GetAsync($"/v1/projects/{_slug}/progress")).Content.ReadAsStringAsync();
        Assert.Empty(prima.GetProperty("entries").EnumerateObject());

        var (autore, _) = await SignIn("autore");
        var (curatore, _) = await SignIn("curatore", curator: ["sdc"]);
        Guid unit;
        await using (var db = _pg.NewDb()) unit = await db.UnitKeys.Where(k => k.ProjectId == _projectId && k.Key == "A").Select(k => k.UnitId).SingleAsync();
        var pr = await autore.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language = "sdc", text = "[ESEMPIO] uno" });
        Assert.Equal(HttpStatusCode.Created, pr.StatusCode);
        var pid = (await J(pr)).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.OK, (await curatore.PostAsJsonAsync($"/v1/proposals/{pid}/approve", new { text = (string?)null })).StatusCode);

        var dopo = await J(await client.GetAsync(url));
        Assert.Equal("[ESEMPIO] uno", dopo.GetProperty("entries").GetProperty("x").GetProperty("A").GetString());
        Assert.NotEqual(avanzamentoPrima, await (await client.GetAsync($"/v1/projects/{_slug}/progress")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Anche_un_nuovo_sorgente_rifa_il_catalogo()
    {
        await Load(U("Uno", 1, "A"));
        var client = _factory.CreateClient();
        var url = $"/v1/catalogs/{_slug}/sdc/latest";
        var prima = (await client.GetAsync(url)).Headers.ETag!.Tag;
        Assert.Equal(HttpStatusCode.OK, (await Uploader().PutAsJsonAsync($"/v1/projects/{_slug}/source", new { sourceRevision = "r-nuova", units = new[] { U("Uno", 1, "A"), U("Due", 2, "B") }, existing = Array.Empty<object>() })).StatusCode);
        Assert.NotEqual(prima, (await client.GetAsync(url)).Headers.ETag!.Tag);
    }
}
