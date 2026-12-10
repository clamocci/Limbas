// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Le sette lingue (aperte nell'archivio, come prima nei progetti delle app) e il paese scelto dall'elenco dei comuni.</summary>
[Collection("pg")]
public class LingueEComuniTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private static readonly string[] Tutte = ["sdc", "algherese", "src", "tabarchino", "sdn", "nuorese", "sro"];
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _arch = "a" + Guid.NewGuid().ToString("N")[..10];   // come l'archivio
    private readonly string _app = "m" + Guid.NewGuid().ToString("N")[..10];    // come Macondo
    private readonly Guid _archUnit = Guid.NewGuid();
    private readonly Guid _appUnit = Guid.NewGuid();

    public LingueEComuniTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000" }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        using var db = pg.NewDb();
        var arch = new Project { Id = Guid.NewGuid(), Slug = _arch, Name = "Archivio di prova", AllowsVariants = true, AllLanguages = true };
        var app = new Project { Id = Guid.NewGuid(), Slug = _app, Name = "App di prova" };
        db.Projects.AddRange(arch, app);
        db.Units.Add(new Unit { Id = _archUnit, ProjectId = arch.Id, Text = "parola", Context = "nome f" });
        db.Units.Add(new Unit { Id = _appUnit, ProjectId = app.Id, Text = "Ciao" });
        db.SaveChanges();
    }

    public void Dispose() => _factory.Dispose();

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<HttpClient> SignIn()
    {
        var email = $"l.{Guid.NewGuid():N}@esempio.it";
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        await c.PostAsJsonAsync("/v1/auth/link", new { email });
        var token = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"l-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        return c;
    }

    private static Task<HttpResponseMessage> Propose(HttpClient c, Guid unit, string language, string text, string? comune = null, string? place = null) =>
        c.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language, text, comune, place });

    private async Task<Dictionary<string, bool>> Progress(string slug) =>
        (await J(await _factory.CreateClient().GetAsync($"/v1/projects/{slug}/progress"))).GetProperty("languages").EnumerateArray()
            .ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("open").GetBoolean());

    [Fact]
    public async Task Nell_archivio_sono_aperte_tutte_e_sette_anche_senza_curatore()
    {
        var progress = await Progress(_arch);
        Assert.Equal(Tutte.Order(), progress.Keys.Order());
        Assert.All(progress.Values, Assert.True);

        var c = await SignIn();
        foreach (var language in Tutte)
        {
            Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, language, $"[ESEMPIO] {language}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/v1/projects/{_arch}/next?language={language}")).StatusCode);
        }
        var mie = (await J(await c.GetAsync("/v1/me/proposals"))).EnumerateArray().ToList();
        Assert.Equal(7, mie.Count);
        Assert.All(mie, p => Assert.Equal(_archUnit, p.GetProperty("unitId").GetGuid()));
    }

    [Fact]
    public async Task Nei_progetti_delle_app_le_lingue_dell_archivio_non_ci_sono_e_le_altre_restano_come_prima()
    {
        var progress = await Progress(_app);
        Assert.Equal(new[] { "sdc", "sdn", "src", "sro" }, progress.Keys.Order());
        Assert.Equal(["sdc"], progress.Where(p => p.Value).Select(p => p.Key));

        var c = await SignIn();
        foreach (var language in new[] { "algherese", "tabarchino", "nuorese" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Propose(c, _appUnit, language, "[ESEMPIO] Ciao")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/v1/projects/{_app}/next?language={language}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/v1/catalogs/{_app}/{language}/latest")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsJsonAsync($"/v1/units/{_appUnit}/skip", new { language })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Propose(c, _appUnit, "src", "[ESEMPIO] Ciao")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync($"/v1/catalogs/{_app}/src/latest")).StatusCode);
    }

    [Fact]
    public async Task Il_comune_deve_stare_nell_elenco_e_si_salva_con_il_suo_nome()
    {
        var c = await SignIn();
        var res = await Propose(c, _archUnit, "sdc", "[ESEMPIO] uno", comune: "Paese inventato");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("comune", (await J(res)).GetProperty("errors")[0].GetString());

        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] uno", comune: "  sorso ")).StatusCode);
        // Anche `place` accetta solo l'elenco, e salva il nome giusto.
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] due", place: "PORTO TORRES")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] tre", place: "una frazione")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] due", comune: "Porto Torres")).StatusCode);

        await using var db = _pg.NewDb();
        var places = await db.Proposals.Where(p => p.UnitId == _archUnit).OrderBy(p => p.CreatedAt).Select(p => p.Place).ToListAsync();
        Assert.Equal(["Sorso", "Porto Torres"], places);
    }

    [Fact]
    public void I_comuni_sono_377_e_ognuno_ha_una_delle_sette_lingue()
    {
        Assert.Equal(377, Comuni.All.Count);
        Assert.Equal(377, Comuni.All.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(Comuni.All, c => Assert.Contains(c.Language, new[] { "sdc", "algherese", "src", "tabarchino", "sdn", "nuorese", "sro" }));
        var perLingua = Comuni.All.GroupBy(c => c.Language!).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int> { ["sro"] = 215, ["src"] = 104, ["nuorese"] = 28, ["sdn"] = 20, ["sdc"] = 7, ["tabarchino"] = 2, ["algherese"] = 1 }.OrderBy(x => x.Key), perLingua.OrderBy(x => x.Key));
        // La Maddalena è gallurese (nella mappa di Dch è corso); i paesi che la mappa nella home ha sempre avuto restano com'erano.
        Assert.Equal("sdn", Comuni.Find("La Maddalena")!.Language);
        Assert.Equal("sdc", Comuni.Find("Sorso")!.Language);
        Assert.Equal("nuorese", Comuni.Find("Orgosolo")!.Language);
    }

    [Fact]
    public void Ogni_significato_delle_parole_con_piu_categorie_ha_una_riga_di_esempio()
    {
        var radice = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(radice.FullName, "data", "archivio", "lemmi-10000.tsv"))) radice = radice.Parent!;
        string[][] Righe(string name) => File.ReadAllLines(Path.Combine(radice.FullName, "data", "archivio", name)).Skip(1).Select(l => l.Split('\t')).ToArray();

        // Gli esempi sono per le parole del nucleo (le prime 3000 righe): fuori, la pagina della parola mostra solo il nome grammaticale.
        var attese = Righe("lemmi-10000.tsv").Take(3000).GroupBy(r => r[1]).Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(r => (r[1], r[2]))).ToList();
        var esempi = Righe("esempi-significati.tsv");
        Assert.Equal(attese.Order(), esempi.Select(r => (r[0], r[1])).Order());
        foreach (var r in esempi)
        {
            // Senza esempio serve la nota che dice perché; con l'esempio, la parola è evidenziata una volta sola.
            if (r[2].Length == 0) Assert.NotEqual("", r[3]);
            else Assert.Single(Regex.Matches(r[2], @"\*[^*]+\*"));
        }
    }
}
