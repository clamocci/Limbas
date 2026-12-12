// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Macondo;
using Limbas.Application;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Progetti con varianti (l'archivio delle parole) e, per confronto, Macondo che resta com'era.</summary>
[Collection("pg")]
public partial class VariantiApiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _var = "v" + Guid.NewGuid().ToString("N")[..10];   // progetto con varianti
    private readonly string _std = "s" + Guid.NewGuid().ToString("N")[..10];   // progetto come Macondo
    private readonly string _tokenVar = ProjectTokens.Generate();
    private readonly string _tokenStd = ProjectTokens.Generate();
    private readonly Guid _varId = Guid.NewGuid();
    private readonly Guid _stdId = Guid.NewGuid();

    public VariantiApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000" }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _varId, Slug = _var, Name = "Varianti", UploadTokenHash = ProjectTokens.Hash(_tokenVar), AllowsVariants = true });
        db.Projects.Add(new Project { Id = _stdId, Slug = _std, Name = "Standard", UploadTokenHash = ProjectTokens.Hash(_tokenStd) });
        db.SaveChanges();
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending)
            .ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
        db.Curators.ExecuteDelete();
    }

    public void Dispose() { _factory.Dispose(); SpegniLeNuove(); }

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task Load(string slug, string token, params (string Text, int Priority, string Section)[] units)
    {
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var body = new
        {
            sourceRevision = "r",
            units = units.Select(u => new { text = u.Text, context = "", section = u.Section, note = (string?)null, priority = u.Priority, keys = Array.Empty<object>() }).ToArray(),
            existing = Array.Empty<object>(),
        };
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/v1/projects/{slug}/source", body)).StatusCode);
    }

    private async Task<Guid> UnitId(Guid projectId, string text)
    {
        await using var db = _pg.NewDb();
        return await db.Units.Where(u => u.ProjectId == projectId && u.Text == text).Select(u => u.Id).SingleAsync();
    }

    private async Task<(HttpClient Client, Guid UserId)> SignIn(string tag, string[]? curator = null)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        foreach (var l in curator ?? []) db.Curators.Add(new Curator { UserId = id, LanguageCode = l });
        await db.SaveChangesAsync();
        return (c, id);
    }

    private static Task<HttpResponseMessage> Propose(HttpClient c, Guid unit, string text, string? place = null) =>
        c.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language = "sdc", text, place });

    private static async Task<Guid> Proposed(HttpClient c, Guid unit, string text, string? place = null)
    {
        var res = await Propose(c, unit, text, place);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return Guid.Parse((await J(res)).GetProperty("id").GetString()!);
    }

    private static Task<HttpResponseMessage> Approve(HttpClient c, Guid id, string? text = null) => c.PostAsJsonAsync($"/v1/proposals/{id}/approve", new { text });
    private async Task<ProposalStatus> Status(Guid id) { await using var db = _pg.NewDb(); return (await db.Proposals.SingleAsync(p => p.Id == id)).Status; }

    // ---- il progetto ----------------------------------------------------------------------

    [Fact]
    public async Task Archivio_esiste_con_le_varianti_e_macondo_no()
    {
        await using var db = _pg.NewDb();
        var archivio = await db.Projects.SingleAsync(p => p.Slug == "archivio");
        Assert.Equal(new Guid("00000000-0000-0000-0000-00000000a002"), archivio.Id);
        Assert.Equal("Archivio delle parole", archivio.Name);
        Assert.True(archivio.AllowsVariants);
        Assert.False((await db.Projects.SingleAsync(p => p.Slug == "macondo")).AllowsVariants);
    }

    [Fact]
    public async Task Il_caricamento_dell_archivio_senza_token_resta_401()
    {
        var c = _factory.CreateClient();
        var res = await c.PutAsJsonAsync("/v1/projects/archivio/source", new { sourceRevision = "r", units = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // ---- proposte -------------------------------------------------------------------------

    [Fact]
    public async Task Con_le_varianti_la_forma_uguale_all_italiano_si_puo_proporre_e_in_macondo_no()
    {
        await Load(_var, _tokenVar, ("acqua", 1, "Nomi"));
        await Load(_std, _tokenStd, ("acqua", 1, "Nomi"));
        var (c, _) = await SignIn("a");
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, await UnitId(_varId, "acqua"), "acqua")).StatusCode);
        var res = await Propose(c, await UnitId(_stdId, "acqua"), "acqua");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("same_as_source", (await J(res)).GetProperty("errors")[0].GetString());
    }

    [Fact]
    public async Task Il_paese_e_solo_un_comune_dell_elenco_e_negli_altri_progetti_si_ignora()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        await Load(_std, _tokenStd, ("pane", 1, "Nomi"));
        var (c, _) = await SignIn("a");
        var unit = await UnitId(_varId, "pane");

        foreach (var bad in new[] { new string('x', 81), "a<b", "una frazione" })
        {
            var res = await Propose(c, unit, "[ESEMPIO] pane", bad);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            var body = await J(res);
            Assert.Equal("invalid_text", body.GetProperty("error").GetString());
            Assert.Equal("comune", body.GetProperty("errors")[0].GetString());
        }

        var p1 = await Proposed(c, unit, "[ESEMPIO] pane", "  Sassari  ");
        var p2 = await Proposed(c, unit, "[ESEMPIO] pane", "   ");          // vuoto = nessun luogo
        var p3 = await Proposed(c, await UnitId(_stdId, "pane"), "[ESEMPIO] pane", "Sassari");
        await using var db = _pg.NewDb();
        Assert.Equal("Sassari", (await db.Proposals.SingleAsync(p => p.Id == p1)).Place);
        Assert.Null((await db.Proposals.SingleAsync(p => p.Id == p2)).Place);
        var std = await db.Proposals.SingleAsync(p => p.Id == p3);
        Assert.Null(std.Place);
        Assert.False(std.IsVariant);
        Assert.True((await db.Proposals.SingleAsync(p => p.Id == p1)).IsVariant);
    }

    [Fact]
    public async Task La_stessa_forma_con_un_luogo_diverso_non_e_un_doppione()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var (c, _) = await SignIn("a");
        var (d, _) = await SignIn("d");
        var unit = await UnitId(_varId, "pane");
        await Proposed(c, unit, "[ESEMPIO] pane", "Sassari");
        Assert.Equal(HttpStatusCode.Conflict, (await Propose(d, unit, "[ESEMPIO] pane", "Sassari")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Propose(d, unit, "[ESEMPIO] pane", "Stintino")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Propose(d, unit, "[ESEMPIO] pane")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Propose(c, unit, "[ESEMPIO] pane")).StatusCode);
    }

    // ---- approvazione ---------------------------------------------------------------------

    [Fact]
    public async Task Due_approvazioni_convivono_nell_archivio_e_l_altra_proposta_resta_in_attesa()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (e, _) = await SignIn("e");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        var unit = await UnitId(_varId, "pane");
        var p1 = await Proposed(a, unit, "[ESEMPIO] pane", "Sassari");
        var p2 = await Proposed(b, unit, "[ESEMPIO] pane", "Stintino");
        var p3 = await Proposed(e, unit, "[ESEMPIO] pane", "Porto Torres");

        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p2)).StatusCode);
        Assert.Equal(ProposalStatus.Approved, await Status(p1));
        Assert.Equal(ProposalStatus.Approved, await Status(p2));
        Assert.Equal(ProposalStatus.Pending, await Status(p3));

        // Il catalogo di un progetto con varianti non si rompe con più approvate.
        var cat = await _factory.CreateClient().GetAsync($"/v1/catalogs/{_var}/sdc/latest");
        Assert.Equal(HttpStatusCode.OK, cat.StatusCode);

        // La coda di revisione, filtrata per progetto, dice il progetto e mostra le approvate coi luoghi.
        var q = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_var}"));
        Assert.Equal(_var, q.GetProperty("unit").GetProperty("project").GetString());
        Assert.True(q.GetProperty("unit").GetProperty("allowsVariants").GetBoolean());
        Assert.Equal(2, q.GetProperty("approved").GetArrayLength());
        Assert.Equal("Porto Torres", q.GetProperty("proposals")[0].GetProperty("place").GetString());
    }

    [Fact]
    public async Task In_macondo_approvare_mette_da_parte_le_altre()
    {
        await Load(_std, _tokenStd, ("pane", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        var unit = await UnitId(_stdId, "pane");
        var p1 = await Proposed(a, unit, "[ESEMPIO] pane");
        var p2 = await Proposed(b, unit, "[ESEMPIO] pane bianco");
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p1)).StatusCode);
        Assert.Equal(ProposalStatus.Approved, await Status(p1));
        Assert.Equal(ProposalStatus.Superseded, await Status(p2));
    }

    [Fact]
    public async Task Approvare_con_testo_corretto_conserva_luogo_e_variante_e_sostituisce_solo_l_originale()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        var unit = await UnitId(_varId, "pane");
        var altra = await Proposed(b, unit, "[ESEMPIO] pane", "Stintino");
        var orig = await Proposed(a, unit, "[ESEMPIO] pane", "Sassari");
        var res = await Approve(cur, orig, "[ESEMPIO] pane nuovo");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var newId = Guid.Parse((await J(res)).GetProperty("approvedId").GetString()!);
        await using var db = _pg.NewDb();
        var nuova = await db.Proposals.SingleAsync(p => p.Id == newId);
        Assert.Equal("Sassari", nuova.Place);
        Assert.True(nuova.IsVariant);
        Assert.Equal(ProposalStatus.Approved, nuova.Status);
        Assert.Equal(ProposalStatus.Superseded, await Status(orig));
        Assert.Equal(ProposalStatus.Pending, await Status(altra));
    }

    [Fact]
    public async Task Annullare_un_rifiuto_con_una_approvata_vale_per_le_varianti_e_non_per_macondo()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        await Load(_std, _tokenStd, ("pane", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        foreach (var (pid, variants) in new[] { (_varId, true), (_stdId, false) })
        {
            var unit = await UnitId(pid, "pane");
            var rej = await Proposed(a, unit, "[ESEMPIO] pane", "Sassari");
            var ok = await Proposed(b, unit, "[ESEMPIO] pane bello", "Stintino");
            Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{rej}/reject", new { reason = "no" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Approve(cur, ok)).StatusCode);
            var undo = await cur.PostAsync($"/v1/proposals/{rej}/undo", null);
            Assert.Equal(variants ? HttpStatusCode.NoContent : HttpStatusCode.Conflict, undo.StatusCode);
        }
    }

    // ---- la prossima parola ---------------------------------------------------------------

    [Fact]
    public async Task Next_ripropone_la_parola_gia_approvata_ma_non_a_chi_ha_gia_una_sua_proposta()
    {
        await Load(_var, _tokenVar, ("alta", 9, "Aggettivi"), ("bassa", 1, "Aggettivi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        var alta = await UnitId(_varId, "alta");
        var pa = await Proposed(a, alta, "[ESEMPIO] alta", "Sassari");
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, pa)).StatusCode);

        // b: prima la parola senza nessuna forma («bassa»), anche se ha meno priorità
        var first = await J(await b.GetAsync($"/v1/projects/{_var}/next?language=sdc"));
        Assert.Equal("bassa", first.GetProperty("unit").GetProperty("text").GetString());
        Assert.Equal(2, first.GetProperty("remaining").GetInt32());
        var bassa = await UnitId(_varId, "bassa");
        Assert.Equal(HttpStatusCode.NoContent, (await b.PostAsJsonAsync($"/v1/units/{bassa}/skip", new { language = "sdc" })).StatusCode);

        // poi «alta», ancora lì con la forma approvata e il luogo
        var nb = await J(await b.GetAsync($"/v1/projects/{_var}/next?language=sdc"));
        Assert.Equal("alta", nb.GetProperty("unit").GetProperty("text").GetString());
        var appr = nb.GetProperty("approved");
        Assert.Equal(1, appr.GetArrayLength());
        Assert.Equal("[ESEMPIO] alta", appr[0].GetProperty("text").GetString());
        Assert.Equal("Sassari", appr[0].GetProperty("place").GetString());
        Assert.Equal(1, nb.GetProperty("remaining").GetInt32());

        // a: ha già una sua approvata su «alta», passa a «bassa»
        var na = await J(await a.GetAsync($"/v1/projects/{_var}/next?language=sdc"));
        Assert.Equal("bassa", na.GetProperty("unit").GetProperty("text").GetString());
        Assert.Equal(0, na.GetProperty("approved").GetArrayLength());

        // una proposta in attesa propria esclude pure
        await Proposed(a, await UnitId(_varId, "bassa"), "[ESEMPIO] bassa");
        Assert.True((await J(await a.GetAsync($"/v1/projects/{_var}/next?language=sdc"))).GetProperty("finished").GetBoolean());
    }

    [Fact]
    public async Task Next_in_macondo_ha_approved_vuoto_e_non_ripropone_le_approvate()
    {
        await Load(_std, _tokenStd, ("alta", 9, "Aggettivi"), ("bassa", 1, "Aggettivi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, await Proposed(a, await UnitId(_stdId, "alta"), "[ESEMPIO] alta"))).StatusCode);
        var nb = await J(await b.GetAsync($"/v1/projects/{_std}/next?language=sdc"));
        Assert.Equal("bassa", nb.GetProperty("unit").GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.Array, nb.GetProperty("approved").ValueKind);
        Assert.Equal(0, nb.GetProperty("approved").GetArrayLength());
    }

    // ---- revisione per progetto, i miei contributi ----------------------------------------

    [Fact]
    public async Task La_revisione_senza_progetto_vede_tutto_e_con_progetto_solo_quello_e_remaining_lo_rispetta()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        await Load(_std, _tokenStd, ("vino", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        await Proposed(a, await UnitId(_varId, "pane"), "[ESEMPIO] pane");
        await Proposed(a, await UnitId(_stdId, "vino"), "[ESEMPIO] vino");

        Assert.Equal(2, (await J(await cur.GetAsync("/v1/review?language=sdc"))).GetProperty("remaining").GetInt32());
        var v = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_var}"));
        Assert.Equal(1, v.GetProperty("remaining").GetInt32());
        Assert.Equal("pane", v.GetProperty("unit").GetProperty("text").GetString());
        var s = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_std}"));
        Assert.Equal("vino", s.GetProperty("unit").GetProperty("text").GetString());
        Assert.False(s.GetProperty("unit").GetProperty("allowsVariants").GetBoolean());
        var nessuno = await J(await cur.GetAsync("/v1/review?language=sdc&project=inesistente"));
        Assert.True(nessuno.GetProperty("finished").GetBoolean());
    }

    [Fact]
    public async Task I_miei_contributi_portano_progetto_e_luogo()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        await Proposed(a, await UnitId(_varId, "pane"), "[ESEMPIO] pane", "Sassari");
        var mine = await J(await a.GetAsync("/v1/me/proposals"));
        Assert.Equal(1, mine.GetArrayLength());
        Assert.Equal(_var, mine[0].GetProperty("project").GetString());
        Assert.Equal("Sassari", mine[0].GetProperty("place").GetString());
    }

    // ---- il caricamento dell'elenco vero --------------------------------------------------

    private static string Tsv()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "data", "archivio", "lemmi-10000.tsv");
            if (File.Exists(f)) return f;
        }
        throw new FileNotFoundException("lemmi-10000.tsv");
    }

    [Fact]
    public async Task Load_forms_approva_senza_autore_sulle_parole_esistenti_e_non_duplica()
    {
        var lemmi = Tsv();
        var forme = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(lemmi)!, "..", "..", "backend", "Limbas.Tests", "Fixtures", "forme-riservate-prova.tsv"));   // 4 righe inventate, formato del volume riservato
        var righe = File.ReadAllLines(forme).Length - 1;

        async Task<WordLoader.FormsResult> Run()
        {
            await using var db = _pg.NewDb();
            var loader = new WordLoader(db, new SourceImporter(db, TimeProvider.System));
            await loader.LoadAsync(lemmi);
            return await loader.LoadFormsAsync(forme, "sdc");
        }
        var prima = await Run();
        var seconda = await Run();

        Assert.Equal(0, prima.Skipped);
        Assert.Equal(righe, prima.Added + prima.AlreadyThere);
        Assert.Equal(0, seconda.Added);
        Assert.Equal(righe, seconda.AlreadyThere);
        await using var check = _pg.NewDb();
        var cavallo = await check.Proposals.SingleAsync(p => p.Text == "cabaddu" && p.LanguageCode == "sdc");
        Assert.Equal(ProposalStatus.Approved, cavallo.Status);
        Assert.Equal(ProposalOrigin.Import, cavallo.Origin);
        Assert.Null(cavallo.AuthorId);
        Assert.True(cavallo.IsVariant);
    }

    [Fact]
    public async Task Load_words_carica_tutte_le_righe_del_tsv_e_il_rilancio_non_aggiunge_niente()
    {
        var file = Tsv();
        var righe = File.ReadAllLines(file).Skip(1).Count(l => !string.IsNullOrWhiteSpace(l));
        Assert.Equal(10000, righe);

        async Task<Limbas.Contracts.SourceResult> Run()
        {
            await using var db = _pg.NewDb();
            return await new WordLoader(db, new SourceImporter(db, TimeProvider.System)).LoadAsync(file);
        }
        var prima = await Run();
        var seconda = await Run();

        await using var check = _pg.NewDb();
        var unita = await check.Units.Where(u => u.ProjectId == new Guid("00000000-0000-0000-0000-00000000a002") && u.Active).ToListAsync();
        Assert.Equal(righe, unita.Count);
        Assert.Equal(righe, prima.Added + prima.Unchanged);
        Assert.Equal(0, seconda.Added + seconda.Reactivated + seconda.Deactivated);
        Assert.Equal(righe, seconda.Unchanged);

        // il nucleo sono le prime 3000 righe; la prima parola ha la priorità più alta; sezioni plurali; nessuna chiave
        var prime = unita.OrderByDescending(u => u.Priority).First();
        var core = File.ReadAllLines(file).Skip(1).Take(WordLoader.CoreCount).Select(l => l.Split('\t')).Select(r => (r[1], r[2])).ToHashSet();
        Assert.Equal(WordLoader.CoreCount, unita.Count(u => u.Core));
        Assert.All(unita, u => Assert.Equal(core.Contains((u.Text, u.Context)), u.Core));
        Assert.Equal("essere", prime.Text);
        Assert.Equal("verbo", prime.Context);
        Assert.Equal("Verbi", prime.Section);
        var volgari = File.ReadAllLines(file).Skip(1).Select(l => l.Split('\t')).Where(r => r.Length > 4 && r[4] == "volgare").Select(r => r[1]).ToHashSet();
        Assert.NotEmpty(volgari);
        // tutto il nucleo prima delle altre; dentro ciascun gruppo le volgari in fondo
        Assert.True(unita.Where(u => u.Core).Min(u => u.Priority) > unita.Where(u => !u.Core).Max(u => u.Priority));
        foreach (var gruppo in new[] { true, false })
        {
            var qui = unita.Where(u => u.Core == gruppo).ToList();
            Assert.True(qui.Where(u => volgari.Contains(u.Text)).Max(u => u.Priority) < qui.Where(u => !volgari.Contains(u.Text)).Min(u => u.Priority));
        }
        Assert.Equal(unita.Max(u => u.Priority), prime.Priority);
        Assert.Null(prime.Note);
        Assert.Equal(0, await check.UnitKeys.CountAsync(k => k.ProjectId == prime.ProjectId));
        Assert.All(unita.Where(u => u.Context.StartsWith("nome")), u => Assert.Equal("Nomi", u.Section));
        Assert.Contains(unita, u => u.Section == "Aggettivi");
        Assert.DoesNotContain(unita, u => string.IsNullOrEmpty(u.Section));
        await SvuotaArchivio();
    }

    /// <summary>Il database è condiviso: le diecimila parole non restano attive per gli altri test, che caricano pochi file e fermerebbero il caricamento (too_many_removed).</summary>
    internal async Task SvuotaArchivio()
    {
        await using var db = _pg.NewDb();
        await db.Units.Where(u => u.ProjectId == new Guid("00000000-0000-0000-0000-00000000a002") && u.Active)
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.Active, false).SetProperty(u => u.Core, false));
    }

    [Fact]
    public async Task Correggere_una_forma_importata_tiene_fonte_e_licenza()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var unit = await UnitId(_varId, "pane");
        var id = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            db.Proposals.Add(new Proposal
            {
                Id = id, UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] pani", Origin = ProposalOrigin.Import, Status = ProposalStatus.Approved,
                CreatedAt = DateTimeOffset.UtcNow, DecidedAt = DateTimeOffset.UtcNow, IsVariant = true,
                Source = "Wikizionario italiano, voce «pani»", SourceUrl = "https://it.wiktionary.org/wiki/pani", License = FormLicenses.CcBySa,
            });
            await db.SaveChangesAsync();
        }
        var (cur, _) = await SignIn("cur", ["sdc"]);
        Assert.Equal(HttpStatusCode.OK, (await cur.PostAsJsonAsync($"/v1/proposals/{id}/correct", new { text = "[ESEMPIO] pà" })).StatusCode);

        var storia = await J(await cur.GetAsync($"/v1/proposals/{id}/history"));
        var credit = storia.GetProperty("approved")[0].GetProperty("credit");
        Assert.Equal(FormLicenses.CcBySa, credit.GetProperty("license").GetString());
        Assert.Equal("https://it.wiktionary.org/wiki/pani", credit.GetProperty("sources")[0].GetProperty("url").GetString());
        Assert.True(credit.GetProperty("reviewed").GetBoolean());
    }

    // ---- correzioni della review ------------------------------------------------------------

    private async Task<bool> Offered(HttpClient c, string unitText)
    {
        var r = await J(await c.GetAsync($"/v1/projects/{_var}/next?language=sdc"));
        return !r.GetProperty("finished").GetBoolean() && r.GetProperty("unit").GetProperty("text").GetString() == unitText;
    }

    [Fact]
    public async Task Next_con_varianti_non_riconsiglia_la_parola_a_chi_ha_sostenuto_una_proposta_poi_approvata_o_messa_da_parte_o_corretta()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var unit = await UnitId(_varId, "pane");
        var (autore, _) = await SignIn("a");
        var (sost1, _) = await SignIn("s1");
        var (sost2, _) = await SignIn("s2");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        var daApprovare = await Proposed(autore, unit, "[ESEMPIO] pane", "Sassari");
        var daCorreggere = await Proposed(await Task.FromResult(sost2), unit, "[ESEMPIO] pane bianco", "Stintino");
        Assert.False(await Offered(sost1, "pane"));            // ha proposte in attesa: all'archivio non si propone
        Assert.Equal(HttpStatusCode.OK, (await sost1.PostAsync($"/v1/proposals/{daApprovare}/support", null)).StatusCode);
        Assert.False(await Offered(sost1, "pane"));            // sostenuta e ancora in attesa

        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, daApprovare)).StatusCode);
        Assert.False(await Offered(sost1, "pane"));            // sostenuta e ora approvata

        // una proposta corretta e approvata: chi l'ha scritta (e la originale ora Superseded) non rivede la parola
        var corretta = Guid.Parse((await J(await Approve(cur, daCorreggere, "[ESEMPIO] pane bianco nuovo"))).GetProperty("approvedId").GetString()!);
        Assert.Equal(ProposalStatus.Superseded, await Status(daCorreggere));
        Assert.False(await Offered(sost2, "pane"));
        _ = corretta;

        var (altro, _) = await SignIn("z");
        Assert.True(await Offered(altro, "pane"));             // chi non c'entra continua a vederla
    }

    [Fact]
    public async Task Approvare_una_variante_gia_approvata_con_lo_stesso_testo_e_luogo_e_409_anche_con_maiuscole_diverse()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var unit = await UnitId(_varId, "pane");
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (e, _) = await SignIn("e");
        var (cur, _) = await SignIn("c", curator: ["sdc"]);
        var p1 = await Proposed(a, unit, "[ESEMPIO] Pane", "Sassari");
        var p2 = await Proposed(b, unit, "[ESEMPIO] pane", "Porto Torres");
        await using (var db = _pg.NewDb())      // un doppione già in attesa (la proposta, ora, lo rifiuterebbe)
            await db.Proposals.Where(x => x.Id == p2).ExecuteUpdateAsync(u => u.SetProperty(x => x.Place, "sassari"));
        var p3 = await Proposed(e, unit, "[ESEMPIO] pane", "Stintino");
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p1)).StatusCode);
        var res = await Approve(cur, p2);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("duplicate_variant", (await J(res)).GetProperty("error").GetString());
        Assert.Equal(ProposalStatus.Pending, await Status(p2));
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p3)).StatusCode);        // luogo diverso: ammessa
        // una correzione che porta al doppione è rifiutata allo stesso modo
        var p4 = await Proposed(a, unit, "[ESEMPIO] altro", "Sassari");
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(cur, p4, "[ESEMPIO] PANE")).StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(p4));
    }

    [Fact]
    public async Task Proporre_un_doppione_con_varianti_e_409_anche_con_maiuscole_diverse()
    {
        await Load(_var, _tokenVar, ("pane", 1, "Nomi"));
        var unit = await UnitId(_varId, "pane");
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        await Proposed(a, unit, "[ESEMPIO] Pane", "Sassari");
        var res = await Propose(b, unit, "[ESEMPIO] pane", "SASSARI");
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("already_proposed", (await J(res)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Created, (await Propose(b, unit, "[ESEMPIO] pane")).StatusCode);      // senza luogo: è un'altra forma
    }

    [Fact]
    public void Le_parole_volgari_si_caricano_tutte_ma_in_fondo()
    {
        var up = WordLoader.Parse([
            "posizione\tlemma\tcategoria\tfrequenza\tnota\tforme_viste",
            "1\tessere\tverbo\t10\t\tè",
            "2\tcazzo\tnome m\t9\tvolgare\tcazzo",
            "3\tavere\tverbo\t8\t\tha",
            "4\tmerda\tnome f\t7\tVolgare\tmerda",
        ]);
        Assert.Equal(4, up.Units!.Count);
        var normali = up.Units.Where(u => u.Text is "essere" or "avere").Select(u => u.Priority);
        var volgari = up.Units.Where(u => u.Text is "cazzo" or "merda").Select(u => u.Priority);
        Assert.True(normali.Min() > volgari.Max());
        Assert.True(up.Units.Single(u => u.Text == "cazzo").Priority > up.Units.Single(u => u.Text == "merda").Priority);   // l'ordine fra loro resta
    }
}
