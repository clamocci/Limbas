// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

[Collection("pg")]
public class MacondoApiTests : IDisposable
{
    private readonly PostgresFixture _pg;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _slug = "t" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _token = ProjectTokens.Generate();
    private readonly Guid _projectId = Guid.NewGuid();

    public MacondoApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString })));
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _projectId, Slug = _slug, Name = "Prova", UploadTokenHash = ProjectTokens.Hash(_token) });
        db.SaveChanges();
    }

    public void Dispose() => _factory.Dispose();

    // ---- aiuti ----------------------------------------------------------------------------

    private static object Unit(string text, string? context = null, params (string App, string Key)[] keys) => new
    {
        text, context = context ?? "", section = "Prova", note = "n", priority = 1,
        keys = keys.Select(k => new { app = k.App, key = k.Key }).ToArray(),
    };

    private async Task<HttpResponseMessage> Put(object body, bool force = false, string? token = null)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token ?? _token);
        return await client.PutAsJsonAsync($"/v1/projects/{_slug}/source{(force ? "?force=true" : "")}", body);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static object Upload(object[] units, object[]? existing = null, string rev = "r1") =>
        new { sourceRevision = rev, units, existing = existing ?? [] };

    private async Task<JsonElement> PutOk(object body)
    {
        var res = await Put(body);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await Json(res);
    }

    private async Task Approve(string app, string key, string lang, string text, Guid? author = null, bool nameHidden = false)
    {
        await using var db = _pg.NewDb();
        var unit = await db.UnitKeys.Where(k => k.App == app && k.Key == key && k.ProjectId == _projectId)
            .Select(k => k.UnitId).SingleAsync();
        db.Proposals.Add(new Proposal
        {
            Id = Guid.NewGuid(), UnitId = unit, LanguageCode = lang, Text = text, AuthorId = author,
            Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow,
            AuthorNameHidden = nameHidden,
        });
        await db.SaveChangesAsync();
    }

    private async Task<JsonElement> Catalog(string lang = "sdc") =>
        await Json(await _factory.CreateClient().GetAsync($"/v1/catalogs/{_slug}/{lang}/latest"));

    // ---- accesso --------------------------------------------------------------------------

    [Fact]
    public async Task Senza_token_o_con_token_sbagliato_risponde_401()
    {
        var client = _factory.CreateClient();
        var body = Upload([Unit("Ciao")]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync($"/v1/projects/{_slug}/source", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(body, token: "lmb_sbagliato")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(body, token: ProjectTokens.Generate())).StatusCode);
    }

    [Fact]
    public async Task Un_progetto_inesistente_risponde_come_un_token_sbagliato()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var res = await client.PutAsJsonAsync("/v1/projects/non-esiste/source", Upload([Unit("Ciao")]));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Il_token_di_un_progetto_non_vale_per_un_altro()
    {
        await using var db = _pg.NewDb();
        var altro = "a" + Guid.NewGuid().ToString("N")[..10];
        db.Projects.Add(new Project { Id = Guid.NewGuid(), Slug = altro, Name = "Altro", UploadTokenHash = ProjectTokens.Hash(ProjectTokens.Generate()) });
        await db.SaveChangesAsync();
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PutAsJsonAsync($"/v1/projects/{altro}/source", Upload([Unit("Ciao")]))).StatusCode);
    }

    [Fact]
    public async Task Sul_database_resta_solo_l_hash_del_token()
    {
        await using var db = _pg.NewDb();
        var hash = (await db.Projects.SingleAsync(p => p.Slug == _slug)).UploadTokenHash;
        Assert.NotNull(hash);
        Assert.DoesNotContain(_token, hash);
    }

    // ---- caricamento ----------------------------------------------------------------------

    [Fact]
    public async Task Il_primo_caricamento_aggiunge_e_il_secondo_identico_non_cambia_nulla()
    {
        var body = Upload([Unit("Ciao {{name}}", null, ("ionic", "HOME.HELLO"), ("webapp", "HOME.HELLO")), Unit("Esci", null, ("ionic", "LOGOUT"))]);
        var primo = await PutOk(body);
        Assert.Equal(2, primo.GetProperty("added").GetInt32());

        var secondo = await PutOk(body);
        Assert.Equal(0, secondo.GetProperty("added").GetInt32());
        Assert.Equal(0, secondo.GetProperty("deactivated").GetInt32());
        Assert.Equal(0, secondo.GetProperty("reactivated").GetInt32());
        Assert.Equal(2, secondo.GetProperty("unchanged").GetInt32());

        await using var db = _pg.NewDb();
        Assert.Equal(2, await db.Units.CountAsync(u => u.ProjectId == _projectId));
        Assert.Equal(3, await db.UnitKeys.CountAsync(k => k.ProjectId == _projectId));
    }

    [Fact]
    public async Task Lo_stesso_testo_con_contesti_diversi_sono_due_unita()
    {
        await PutOk(Upload([Unit("Chiudi", "finestra", ("ionic", "A")), Unit("Chiudi", "negozio", ("ionic", "B"))]));
        await using var db = _pg.NewDb();
        Assert.Equal(2, await db.Units.CountAsync(u => u.ProjectId == _projectId && u.Text == "Chiudi"));
    }

    [Fact]
    public async Task Se_l_italiano_cambia_nasce_un_unita_nuova_e_la_vecchia_diventa_inattiva_con_le_sue_traduzioni()
    {
        await PutOk(Upload([Unit("Ciao", null, ("ionic", "K1")), Unit("Altro", null, ("ionic", "K2")), Unit("Ancora", null, ("ionic", "K3"))]));
        await Approve("ionic", "K1", "sdc", "[ESEMPIO] Ciao");

        var res = await PutOk(Upload([Unit("Ciao a tutti", null, ("ionic", "K1")), Unit("Altro", null, ("ionic", "K2")), Unit("Ancora", null, ("ionic", "K3"))], rev: "r2"));
        Assert.Equal(1, res.GetProperty("added").GetInt32());
        Assert.Equal(1, res.GetProperty("deactivated").GetInt32());

        await using var db = _pg.NewDb();
        var vecchia = await db.Units.SingleAsync(u => u.ProjectId == _projectId && u.Text == "Ciao");
        Assert.False(vecchia.Active);
        Assert.Empty(await db.UnitKeys.Where(k => k.UnitId == vecchia.Id).ToListAsync());     // la chiave è passata alla nuova
        Assert.Equal(1, await db.Proposals.CountAsync(p => p.UnitId == vecchia.Id));          // mai cancellata
        var nuova = await db.Units.SingleAsync(u => u.ProjectId == _projectId && u.Text == "Ciao a tutti");
        Assert.Equal(1, await db.UnitKeys.CountAsync(k => k.UnitId == nuova.Id && k.Key == "K1"));
        Assert.Equal(0, await db.Proposals.CountAsync(p => p.UnitId == nuova.Id));            // nessuna traduzione attaccata a un testo diverso
        Assert.Equal("r2", (await db.Projects.SingleAsync(p => p.Slug == _slug)).SourceRevision);
    }

    [Fact]
    public async Task Una_frase_sparita_e_tornata_si_riattiva_con_le_sue_traduzioni()
    {
        var a = Unit("Uno", null, ("ionic", "U1"));
        var b = Unit("Due", null, ("ionic", "U2"));
        var c = Unit("Tre", null, ("ionic", "U3"));
        await PutOk(Upload([a, b, c]));
        await Approve("ionic", "U1", "sdc", "[ESEMPIO] Uno");

        var tolta = await PutOk(Upload([b, c]));
        Assert.Equal(1, tolta.GetProperty("deactivated").GetInt32());
        Assert.False((await Catalog()).GetProperty("entries").TryGetProperty("ionic", out _));   // fuori dal catalogo

        var tornata = await PutOk(Upload([a, b, c]));
        Assert.Equal(1, tornata.GetProperty("reactivated").GetInt32());
        Assert.Equal("[ESEMPIO] Uno", (await Catalog()).GetProperty("entries").GetProperty("ionic").GetProperty("U1").GetString());
    }

    [Fact]
    public async Task Una_chiave_puo_passare_da_un_unita_a_un_altra()
    {
        await PutOk(Upload([Unit("Prima", null, ("ionic", "K")), Unit("Resta", null, ("ionic", "R"))]));
        await PutOk(Upload([Unit("Prima", null, ("ionic", "K2")), Unit("Seconda", null, ("ionic", "K")), Unit("Resta", null, ("ionic", "R"))], rev: "r2"));
        await using var db = _pg.NewDb();
        var seconda = await db.Units.SingleAsync(u => u.ProjectId == _projectId && u.Text == "Seconda");
        Assert.Equal("K", (await db.UnitKeys.SingleAsync(k => k.UnitId == seconda.Id)).Key);
    }

    [Fact]
    public async Task Se_spegnerebbe_piu_della_meta_risponde_409_e_il_token_non_puo_forzare()
    {
        object[] tutte = [Unit("A", null, ("x", "1")), Unit("B", null, ("x", "2")), Unit("C", null, ("x", "3")), Unit("D", null, ("x", "4"))];
        await PutOk(Upload(tutte));

        var res = await Put(Upload([tutte[0]], rev: "r2"));               // ne spegnerebbe 3 su 4
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("too_many_removed", (await Json(res)).GetProperty("error").GetString());
        await using (var db = _pg.NewDb())
            Assert.Equal(4, await db.Units.CountAsync(u => u.ProjectId == _projectId && u.Active));   // nulla è cambiato

        var meta = await Put(Upload([tutte[0], tutte[1]], rev: "r2"));    // spegne 2 su 4: esattamente la metà, ammesso
        Assert.Equal(HttpStatusCode.OK, meta.StatusCode);

        var forzato = await Put(Upload([tutte[0]], rev: "r3"), force: true);   // 1 su 2 attive: ammesso comunque
        Assert.Equal(HttpStatusCode.OK, forzato.StatusCode);
        await PutOk(Upload([tutte[0], tutte[1], tutte[2], tutte[3]], rev: "r4"));

        var senzaForce = await Put(Upload([], rev: "r5"));                     // spegnerebbe tutto
        Assert.Equal(HttpStatusCode.Conflict, senzaForce.StatusCode);
        var conForce = await Put(Upload([], rev: "r5"), force: true);          // il parametro non conta più
        Assert.Equal(HttpStatusCode.Conflict, conForce.StatusCode);

        // Sul server (`load-source … --force`) si può.
        using var scope = _factory.Services.CreateScope();
        var project = await scope.ServiceProvider.GetRequiredService<LimbasDb>().Projects.AsNoTracking().SingleAsync(p => p.Id == _projectId);
        var forced = await scope.ServiceProvider.GetRequiredService<Limbas.Infrastructure.Macondo.SourceImporter>()
            .ImportAsync(project, new Limbas.Contracts.SourceUpload("r5", [], []), force: true, CancellationToken.None);
        Assert.Equal(4, forced.Deactivated);
    }

    [Theory]
    [InlineData("testo vuoto")]
    [InlineData("testo doppio")]
    [InlineData("chiave doppia")]
    [InlineData("senza revisione")]
    public async Task Un_caricamento_non_valido_risponde_400_e_non_cambia_nulla(string caso)
    {
        object body = caso switch
        {
            "testo vuoto" => Upload([Unit("  ", null, ("x", "1"))]),
            "testo doppio" => Upload([Unit("Ciao", null, ("x", "1")), Unit("Ciao", null, ("x", "2"))]),
            "chiave doppia" => Upload([Unit("Uno", null, ("x", "1")), Unit("Due", null, ("x", "1"))]),
            _ => new { sourceRevision = "", units = new object[] { Unit("Ciao") } },
        };
        var res = await Put(body);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.Units.CountAsync(u => u.ProjectId == _projectId));
    }

    [Fact]
    public async Task Un_testo_molto_lungo_si_carica()
    {
        var lungo = new string('x', 5000);
        var res = await PutOk(Upload([Unit(lungo, null, ("x", "L"))]));
        Assert.Equal(1, res.GetProperty("added").GetInt32());
    }

    // ---- existing -------------------------------------------------------------------------

    [Fact]
    public async Task Le_traduzioni_esistenti_entrano_in_attesa_e_si_scartano_quelle_non_valide()
    {
        var units = new[]
        {
            Unit("Ciao {{name}}", null, ("ionic", "HELLO"), ("webapp", "HELLO")),
            Unit("Leggi <b>novità</b>", null, ("ionic", "NEWS")),
            Unit("Oggi è {{date}}", null, ("ionic", "TODAY")),
        };
        object E(string app, string key, string lang, string text) => new { app, key, language = lang, text };
        object[] existing =
        [
            E("ionic", "HELLO", "sdc", "[ESEMPIO] Ciao {{name}}"),      // ok
            E("webapp", "HELLO", "sdc", "[ESEMPIO] Ciao {{name}}"),      // stessa unità, stesso testo: doppione
            E("ionic", "HELLO", "src", "[ESEMPIO] Ciao {{name}}"),       // altra lingua: ok
            E("ionic", "NEWS", "sdc", "[ESEMPIO] <b>novità</b>"),        // ok
            E("ionic", "NEWS", "sdc", "<script>x</script>"),             // html diverso
            E("ionic", "TODAY", "sdc", "[ESEMPIO] Oggi"),                // manca il segnaposto
            E("ionic", "TODAY", "sdc", "Oggi è {{date}}"),               // uguale all'italiano
            E("ionic", "NON_ESISTE", "sdc", "[ESEMPIO] x"),              // chiave sconosciuta
            E("ionic", "HELLO", "xxx", "[ESEMPIO] Ciao {{name}}"),       // lingua sconosciuta
        ];
        var res = await PutOk(Upload(units, existing));
        Assert.Equal(3, res.GetProperty("existingImported").GetInt32());
        Assert.Equal(6, res.GetProperty("existingSkipped").GetInt32());

        await using var db = _pg.NewDb();
        var proposte = await db.Proposals.Where(p => db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == _projectId)).ToListAsync();
        Assert.Equal(3, proposte.Count);
        Assert.All(proposte, p => { Assert.Equal(ProposalStatus.Pending, p.Status); Assert.Equal(ProposalOrigin.Import, p.Origin); Assert.Null(p.AuthorId); });

        // ripetere non crea doppioni
        var ancora = await PutOk(Upload(units, existing));
        Assert.Equal(0, ancora.GetProperty("existingImported").GetInt32());
        Assert.Equal(3, await db.Proposals.CountAsync(p => db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == _projectId)));
    }

    // ---- catalogo -------------------------------------------------------------------------

    [Fact]
    public async Task Il_catalogo_ha_solo_traduzioni_approvate_e_chiavi_in_ordine()
    {
        await PutOk(Upload(
        [
            Unit("Zeta", null, ("webapp", "Z.KEY"), ("ionic", "Z.KEY")),
            Unit("Alfa", null, ("ionic", "A.KEY")),
            Unit("Beta", null, ("ionic", "B.KEY")),
        ], existing: [new { app = "ionic", key = "B.KEY", language = "sdc", text = "[ESEMPIO] Beta" }]));     // in attesa: non esce
        await Approve("ionic", "Z.KEY", "sdc", "[ESEMPIO] Zeta");
        await Approve("ionic", "A.KEY", "sdc", "[ESEMPIO] Alfa");
        await Approve("ionic", "A.KEY", "src", "[ESEMPIO] Alfa logudorese");

        var cat = await Catalog("sdc");
        Assert.Equal(_slug, cat.GetProperty("project").GetString());
        Assert.Equal("sdc", cat.GetProperty("language").GetString());
        Assert.Equal("r1", cat.GetProperty("sourceRevision").GetString());
        var entries = cat.GetProperty("entries");
        Assert.Equal(["ionic", "webapp"], entries.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["A.KEY", "Z.KEY"], entries.GetProperty("ionic").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["Z.KEY"], entries.GetProperty("webapp").EnumerateObject().Select(p => p.Name));       // stessa unità, tutte le chiavi
        Assert.Equal("[ESEMPIO] Zeta", entries.GetProperty("webapp").GetProperty("Z.KEY").GetString());
        Assert.Equal("[ESEMPIO] Alfa logudorese", (await Catalog("src")).GetProperty("entries").GetProperty("ionic").GetProperty("A.KEY").GetString());
    }

    [Fact]
    public async Task Il_catalogo_dice_da_quale_italiano_viene_ogni_traduzione_e_lo_segue_se_cambia()
    {
        await PutOk(Upload(
        [
            Unit("Zeta {{name}}", null, ("webapp", "Z.KEY"), ("ionic", "Z.KEY")),
            Unit("Alfa à \"caffè\"", null, ("ionic", "A.KEY")),
            Unit("Senza traduzione", null, ("ionic", "S.KEY")),
        ]));
        await Approve("ionic", "Z.KEY", "sdc", "[ESEMPIO] Zeta");
        await Approve("ionic", "A.KEY", "sdc", "[ESEMPIO] Alfa");

        var cat = await Catalog("sdc");
        var sources = cat.GetProperty("sources");
        Assert.Equal(["ionic", "webapp"], sources.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["A.KEY", "Z.KEY"], sources.GetProperty("ionic").EnumerateObject().Select(p => p.Name));
        Assert.Equal("Alfa à \"caffè\"", sources.GetProperty("ionic").GetProperty("A.KEY").GetString());
        Assert.Equal("Zeta {{name}}", sources.GetProperty("ionic").GetProperty("Z.KEY").GetString());
        Assert.Equal("Zeta {{name}}", sources.GetProperty("webapp").GetProperty("Z.KEY").GetString());

        // Ogni chiave di entries sta in sources, e viceversa: stessa forma.
        foreach (var app in cat.GetProperty("entries").EnumerateObject())
            Assert.Equal(app.Value.EnumerateObject().Select(p => p.Name), sources.GetProperty(app.Name).EnumerateObject().Select(p => p.Name));
        Assert.Equal(cat.GetProperty("entries").EnumerateObject().Count(), sources.EnumerateObject().Count());

        // Le sorgenti coprono l'ETag: cambia l'italiano di una frase (stessa chiave) e il catalogo non risponde 304.
        var client = _factory.CreateClient();
        var etag = (await client.GetAsync($"/v1/catalogs/{_slug}/sdc/latest")).Headers.ETag!.Tag;
        await using (var db = _pg.NewDb())
        {
            var unitId = await db.UnitKeys.Where(k => k.ProjectId == _projectId && k.App == "ionic" && k.Key == "A.KEY").Select(k => k.UnitId).SingleAsync();
            (await db.Units.SingleAsync(u => u.Id == unitId)).Text = "Alfa cambiata";
            await db.SaveChangesAsync();
        }
        var req = new HttpRequestMessage(HttpMethod.Get, $"/v1/catalogs/{_slug}/sdc/latest");
        req.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("Alfa cambiata", (await Json(res)).GetProperty("sources").GetProperty("ionic").GetProperty("A.KEY").GetString());
    }

    [Fact]
    public async Task Il_catalogo_ha_un_ETag_e_risponde_304_se_non_e_cambiato()
    {
        await PutOk(Upload([Unit("Ciao", null, ("ionic", "K"))]));
        await Approve("ionic", "K", "sdc", "[ESEMPIO] Ciao");

        var client = _factory.CreateClient();
        var primo = await client.GetAsync($"/v1/catalogs/{_slug}/sdc/latest");
        var etag = primo.Headers.ETag!.Tag;
        Assert.False(string.IsNullOrEmpty((await Json(primo)).GetProperty("revision").GetString()));   // revision = hash di entries; l'ETag copre tutta la risposta

        var req = new HttpRequestMessage(HttpMethod.Get, $"/v1/catalogs/{_slug}/sdc/latest");
        req.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));
        Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(req)).StatusCode);

    }

    [Fact]
    public async Task Il_catalogo_e_pubblico_e_da_404_per_lingua_o_progetto_inesistenti()
    {
        var client = _factory.CreateClient();      // nessuna autenticazione
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/catalogs/{_slug}/zzz/latest")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/catalogs/non-esiste/sdc/latest")).StatusCode);
        var vuoto = await client.GetAsync($"/v1/catalogs/{_slug}/sdc/latest");       // lingua valida, nessuna approvata
        Assert.Equal(HttpStatusCode.OK, vuoto.StatusCode);
        var corpo = await Json(vuoto);
        Assert.Empty(corpo.GetProperty("entries").EnumerateObject());
        Assert.Empty(corpo.GetProperty("sources").EnumerateObject());
    }

    [Fact]
    public async Task I_ringraziamenti_mostrano_solo_chi_ha_dato_il_consenso()
    {
        var consenso = new User { Id = Guid.NewGuid(), Email = $"c{Guid.NewGuid():N}@esempio.it", Nickname = "Maria S.", ShowName = true, ConsentAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        var privato = new User { Id = Guid.NewGuid(), Email = $"p{Guid.NewGuid():N}@esempio.it", Nickname = "Segreto", ShowName = false, ConsentAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        var tolto = new User { Id = Guid.NewGuid(), Email = $"t{Guid.NewGuid():N}@esempio.it", Nickname = "Tolto", ShowName = true, ConsentAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        await using (var db = _pg.NewDb()) { db.Users.AddRange(consenso, privato, tolto); await db.SaveChangesAsync(); }

        await PutOk(Upload([Unit("Uno", null, ("x", "1")), Unit("Due", null, ("x", "2")), Unit("Tre", null, ("x", "3"))]));
        await Approve("x", "1", "sdc", "[ESEMPIO] Uno", consenso.Id);
        await Approve("x", "2", "sdc", "[ESEMPIO] Due", privato.Id);
        await Approve("x", "3", "sdc", "[ESEMPIO] Tre", tolto.Id, nameHidden: true);

        var cat = await Catalog();
        Assert.Equal(["Maria S."], cat.GetProperty("contributors").EnumerateArray().Select(e => e.GetString()));
        Assert.DoesNotContain("@", cat.GetRawText());       // l'email non esce mai
    }

    [Fact]
    public async Task Il_catalogo_risponde_200_e_non_304_se_cambiano_solo_i_ringraziamenti()
    {
        var utente = new User { Id = Guid.NewGuid(), Email = $"e{Guid.NewGuid():N}@esempio.it", Nickname = "Gianni", ShowName = true, ConsentAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        await using (var db = _pg.NewDb()) { db.Users.Add(utente); await db.SaveChangesAsync(); }
        await PutOk(Upload([Unit("Ciao", null, ("x", "1"))]));
        await Approve("x", "1", "sdc", "[ESEMPIO] Ciao", utente.Id);

        var client = _factory.CreateClient();
        var etag = (await client.GetAsync($"/v1/catalogs/{_slug}/sdc/latest")).Headers.ETag!.Tag;

        await using (var db = _pg.NewDb())
        {
            (await db.Users.SingleAsync(u => u.Id == utente.Id)).ShowName = false;     // toglie il nome: le frasi restano
            await db.SaveChangesAsync();
        }
        var req = new HttpRequestMessage(HttpMethod.Get, $"/v1/catalogs/{_slug}/sdc/latest");
        req.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(etag));
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Empty((await Json(res)).GetProperty("contributors").EnumerateArray());
    }

    [Fact]
    public async Task Il_catalogo_non_ha_proposte_rifiutate_superate_o_in_attesa_e_non_ringrazia_chi_non_ha_consenso_registrato()
    {
        var senzaConsenso = new User { Id = Guid.NewGuid(), Email = $"s{Guid.NewGuid():N}@esempio.it", Nickname = "SenzaConsenso", ShowName = true, CreatedAt = DateTimeOffset.UtcNow };
        var sospeso = new User { Id = Guid.NewGuid(), Email = $"x{Guid.NewGuid():N}@esempio.it", Nickname = "Sospeso", ShowName = true, ConsentAt = DateTimeOffset.UtcNow, IsSuspended = true, CreatedAt = DateTimeOffset.UtcNow };
        await using (var db = _pg.NewDb()) { db.Users.AddRange(senzaConsenso, sospeso); await db.SaveChangesAsync(); }
        await PutOk(Upload([Unit("Uno", null, ("x", "1")), Unit("Due", null, ("x", "2")), Unit("Tre", null, ("x", "3")), Unit("Quattro", null, ("x", "4"))]));
        await Approve("x", "1", "sdc", "[ESEMPIO] Uno", senzaConsenso.Id);
        await Approve("x", "2", "sdc", "[ESEMPIO] Due", sospeso.Id);
        foreach (var (key, status) in new[] { ("3", ProposalStatus.Rejected), ("3", ProposalStatus.Superseded), ("4", ProposalStatus.Pending), ("4", ProposalStatus.Withdrawn) })
        {
            await using var db = _pg.NewDb();
            var unit = await db.UnitKeys.Where(k => k.ProjectId == _projectId && k.Key == key).Select(k => k.UnitId).SingleAsync();
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] no", Origin = ProposalOrigin.User, Status = status, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var cat = await Catalog();
        Assert.Equal(["1", "2"], cat.GetProperty("entries").GetProperty("x").EnumerateObject().Select(p => p.Name));
        Assert.Empty(cat.GetProperty("contributors").EnumerateArray());
    }

    [Fact]
    public async Task L_autore_dell_originale_di_una_correzione_compare_nei_ringraziamenti()
    {
        var autore = new User { Id = Guid.NewGuid(), Email = $"a{Guid.NewGuid():N}@esempio.it", Nickname = "Autore", ShowName = true, ConsentAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        var curatore = new User { Id = Guid.NewGuid(), Email = $"k{Guid.NewGuid():N}@esempio.it", Nickname = "Curatore", ShowName = true, ConsentAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
        await using (var db = _pg.NewDb()) { db.Users.AddRange(autore, curatore); await db.SaveChangesAsync(); }
        await PutOk(Upload([Unit("Ciao", null, ("x", "1"))]));
        Guid unit, originale = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            unit = await db.UnitKeys.Where(k => k.ProjectId == _projectId).Select(k => k.UnitId).SingleAsync();
            db.Proposals.Add(new Proposal { Id = originale, UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] orig", AuthorId = autore.Id, Origin = ProposalOrigin.User, Status = ProposalStatus.Superseded, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] corretta", AuthorId = curatore.Id, OriginalProposalId = originale, Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        Assert.Equal(["Autore", "Curatore"], (await Catalog()).GetProperty("contributors").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Existing_uguale_all_italiano_dopo_la_normalizzazione_si_scarta_e_il_testo_decomposto_resta_invariato()
    {
        var decomposto = "Perche\u0301";                  // "Perché" con l'accento combinante
        var res = await PutOk(Upload([Unit(decomposto, null, ("x", "P"))],
            [new { app = "x", key = "P", language = "sdc", text = "Perch\u00e9" }]));              // uguale in NFC
        Assert.Equal(1, res.GetProperty("existingSkipped").GetInt32());
        var ancora = await PutOk(Upload([Unit(decomposto, null, ("x", "P"))]));
        Assert.Equal(1, ancora.GetProperty("unchanged").GetInt32());
        Assert.Equal(0, ancora.GetProperty("added").GetInt32());
    }

    [Fact]
    public async Task Una_chiave_tolta_da_un_unita_che_resta_attiva_e_poi_rimessa_si_ripristina()
    {
        await PutOk(Upload([Unit("Ciao", null, ("a", "1"), ("b", "1"))]));
        await PutOk(Upload([Unit("Ciao", null, ("a", "1"))], rev: "r2"));
        await using (var db = _pg.NewDb()) Assert.Equal(1, await db.UnitKeys.CountAsync(k => k.ProjectId == _projectId));
        await PutOk(Upload([Unit("Ciao", null, ("a", "1"), ("b", "1"))], rev: "r3"));
        await using (var db = _pg.NewDb()) Assert.Equal(2, await db.UnitKeys.CountAsync(k => k.ProjectId == _projectId));
    }

    [Fact]
    public async Task Un_testo_oltre_i_diecimila_caratteri_si_rifiuta()
    {
        var res = await Put(Upload([Unit(new string('x', 10_001), null, ("x", "L"))]));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Elementi_vuoti_o_json_rotto_rispondono_400_non_500_e_senza_token_401_anche_con_json_rotto()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new { sourceRevision = "r", units = new object?[] { null } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new { sourceRevision = "r", units = new object[] { new { text = "a", keys = new object?[] { null } } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new { sourceRevision = "r", units = new object[] { }, existing = new object?[] { null } })).StatusCode);

        var client = _factory.CreateClient();
        var rotto = new StringContent("{ non è json", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsync($"/v1/projects/{_slug}/source", rotto)).StatusCode);   // prima il token
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var rotto2 = new StringContent("{ non è json", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsync($"/v1/projects/{_slug}/source", rotto2)).StatusCode);
    }
}
