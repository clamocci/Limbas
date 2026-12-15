// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Api.Endpoints;
using Limbas.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>La mappa delle pagine delle parole: chi ci sta, con quale indirizzo, e quanto resta in memoria.</summary>
[Collection("pg-public")]
public class SitemapTests : IDisposable
{
    private readonly PostgresFixture _pg;
    private readonly List<WebApplicationFactory<Program>> _factories = [];

    public SitemapTests(PostgresFixture pg)
    {
        _pg = pg;
        using var db = pg.NewDb();
        db.Database.ExecuteSqlRaw("TRUNCATE limbas.proposal_events, limbas.proposals, limbas.unit_keys, limbas.units CASCADE;");
    }

    public void Dispose() => _factories.ForEach(f => f.Dispose());

    private WebApplicationFactory<Program> Factory(int cacheSeconds = 0)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString,
            ["Web:BaseUrl"] = "http://limbas.localhost",
            ["RateLimits:PublicPerMinute"] = "1",
            ["Public:SitemapCacheSeconds"] = cacheSeconds.ToString(),
        })));
        _factories.Add(factory);
        return factory;
    }

    private void Word(string text, ProposalStatus? form = ProposalStatus.Approved, Guid? project = null, bool active = true, string category = "nome m")
    {
        using var db = _pg.NewDb();
        var unit = new Unit { Id = Guid.NewGuid(), ProjectId = project ?? PublicEndpoints.ArchiveId, Text = text, Context = category, Priority = 1, Active = active };
        db.Units.Add(unit);
        if (form is { } status)
            db.Proposals.Add(new Proposal
            {
                Id = Guid.NewGuid(), UnitId = unit.Id, LanguageCode = "sdc", Text = "[ESEMPIO] forma", Origin = ProposalOrigin.Import, Status = status,
                CreatedAt = DateTimeOffset.UtcNow, DecidedAt = status == ProposalStatus.Pending ? null : DateTimeOffset.UtcNow, IsVariant = true,
            });
        db.SaveChanges();
    }

    private static string[] Locs(string xml) => Regex.Matches(xml, "<loc>([^<]*)</loc>").Select(m => m.Groups[1].Value).ToArray();

    private static async Task<string[]> Sitemap(HttpClient client) => Locs(await client.GetStringAsync("/sitemap-parole.xml"));

    [Fact]
    public async Task Solo_le_parole_con_una_forma_approvata_con_l_indirizzo_del_canonical()
    {
        Word("cavallo");
        Word("cavallo", category: "nome f");                                   // due categorie: un indirizzo solo
        Word("città");
        Word("d'oro");
        Word("di più");
        Word("cavallo", project: WordProjects.LocalId);                        // la stessa scrittura, locale: un altro indirizzo
        Word("ammèntu 'e domo", project: WordProjects.LocalId);
        Word("senza-forme", form: null);
        foreach (var status in new[] { ProposalStatus.Pending, ProposalStatus.Rejected, ProposalStatus.Withdrawn, ProposalStatus.Superseded, ProposalStatus.Removed })
            Word($"solo-{status}", status);
        Word("spenta", active: false);
        Word("di-macondo", project: new Guid("00000000-0000-0000-0000-00000000a001"));
        Word("un proverbio", project: PhraseProjects.SayingsId);
        Word(new string('a', PublicEndpoints.QueryMax + 1));                   // la pagina non si aprirebbe
        Word("Maiuscola", project: WordProjects.LocalId);                      // ?s= si cerca in minuscolo: non si aprirebbe

        var client = Factory().CreateClient();
        var res = await client.GetAsync("/sitemap-parole.xml");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/xml", res.Content.Headers.ContentType!.MediaType);
        var xml = await res.Content.ReadAsStringAsync();
        System.Xml.Linq.XDocument.Parse(xml);
        Assert.DoesNotContain("lastmod", xml);
        Assert.Equal(
        [
            "https://limbas.app/parola/?p=cavallo",
            "https://limbas.app/parola/?p=citt%C3%A0",
            "https://limbas.app/parola/?p=d%27oro",
            "https://limbas.app/parola/?p=di%20pi%C3%B9",
            "https://limbas.app/parola/?s=amm%C3%A8ntu%20%27e%20domo",
            "https://limbas.app/parola/?s=cavallo",
        ], Locs(xml));
    }

    [Fact]
    public async Task Non_ha_il_tetto_delle_letture_pubbliche_e_risponde_anche_a_HEAD()
    {
        Word("cavallo");
        var client = Factory().CreateClient();      // le letture pubbliche qui sono 1 al minuto
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/sitemap-parole.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/sitemap-parole.xml"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/sitemap-parole.xml?pagina=1")).StatusCode);   // un file solo: nessuna pagina
    }

    [Fact]
    public async Task Resta_in_memoria_e_si_rifa_quando_le_pagine_pubbliche_si_rifanno()
    {
        Word("cavallo");
        var factory = Factory(cacheSeconds: 3600);
        var client = factory.CreateClient();
        Assert.Single(await Sitemap(client));
        Word("porta");
        Assert.Single(await Sitemap(client));
        PublicEndpoints.Forget(factory.Services.GetRequiredService<IMemoryCache>(), DateTimeOffset.UtcNow);
        Assert.Equal(2, (await Sitemap(client)).Length);
    }

    [Fact]
    public async Task Ha_un_tetto_suo_contro_chi_la_chiede_a_raffica()
    {
        Word("cavallo");
        var client = Factory().CreateClient();
        for (var i = 0; i < 30; i++) Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/sitemap-parole.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/sitemap-parole.xml")).StatusCode);
    }

    [Fact]
    public void Oltre_il_limite_di_un_file_diventa_un_indice()
    {
        string[] urls = ["https://limbas.app/parola/?p=a", "https://limbas.app/parola/?p=b", "https://limbas.app/parola/?p=c"];
        var indice = SitemapEndpoints.Render(urls, null, max: 2)!;
        Assert.Contains("<sitemapindex", indice);
        Assert.Equal(["https://limbas.app/sitemap-parole.xml?pagina=1", "https://limbas.app/sitemap-parole.xml?pagina=2"], Locs(indice));
        Assert.Equal(urls[..2], Locs(SitemapEndpoints.Render(urls, "1", max: 2)!));
        Assert.Equal(urls[2..], Locs(SitemapEndpoints.Render(urls, "2", max: 2)!));
        foreach (var no in new[] { "0", "3", "x", "" }) Assert.Null(SitemapEndpoints.Render(urls, no, max: 2));
        Assert.Contains("<urlset", SitemapEndpoints.Render(urls, null, max: 3));
        Assert.Equal(50_000, SitemapEndpoints.MaxUrls);
    }

    [Fact]
    public void Gli_indirizzi_sono_quelli_che_scrive_il_sito()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vettori", "indirizzi-parole.json")));
        foreach (var caso in doc.RootElement.EnumerateArray())
            Assert.Equal(caso.GetProperty("atteso").GetString(),
                SitemapEndpoints.WordUrl(caso.GetProperty("parola").GetString()!, caso.GetProperty("locale").GetBoolean()));
    }
}
