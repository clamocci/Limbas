// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Limbas.Tests;

/// <summary>Le categorie di un progetto: avanzamento e ordine, caricamento a blocchi, dove compare e limite di spazio.</summary>
[Collection("pg")]
public class CategorieTests : IDisposable
{
    private readonly PostgresFixture _pg;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _slug = "c" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _token = ProjectTokens.Generate();
    private readonly Guid _projectId = Guid.NewGuid();

    public CategorieTests(PostgresFixture pg)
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

    private static object U(string text, string section, string key, string? screen = null, int? maxLength = null) => new
    {
        text, context = "", section, note = "n", priority = 1, screen, maxLength,
        keys = new[] { new { app = "ionic", key } },
    };

    private async Task<HttpResponseMessage> Put(string? section, object[] units, bool force = false)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var query = new List<string>();
        if (section is not null) query.Add("section=" + Uri.EscapeDataString(section));
        if (force) query.Add("force=true");
        return await client.PutAsJsonAsync($"/v1/projects/{_slug}/source" + (query.Count > 0 ? "?" + string.Join("&", query) : ""),
            new { sourceRevision = "r1", units, existing = Array.Empty<object>() });
    }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<List<Unit>> Units()
    {
        await using var db = _pg.NewDb();
        return await db.Units.AsNoTracking().Where(u => u.ProjectId == _projectId).OrderBy(u => u.Text).ToListAsync();
    }

    private async Task Approve(string key, string lang = "sdc")
    {
        await using var db = _pg.NewDb();
        var unit = await db.UnitKeys.Where(k => k.Key == key && k.ProjectId == _projectId).Select(k => k.UnitId).SingleAsync();
        db.Proposals.Add(new Proposal
        {
            Id = Guid.NewGuid(), UnitId = unit, LanguageCode = lang, Text = "[ESEMPIO] " + key, Origin = ProposalOrigin.User,
            Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<JsonElement> Sections(string lang = "sdc")
    {
        var res = await J(await _factory.CreateClient().GetAsync($"/v1/projects/{_slug}/progress"));
        return res.GetProperty("languages").EnumerateArray().Single(l => l.GetProperty("code").GetString() == lang).GetProperty("sections");
    }

    // ---- caricamento a blocchi -------------------------------------------------------------

    [Fact]
    public async Task Caricare_una_categoria_non_spegne_le_altre()
    {
        Assert.Equal(HttpStatusCode.OK, (await Put(null, [U("Uno", "A", "A1"), U("Due", "A", "A2"), U("Tre", "B", "B1")])).StatusCode);

        var res = await Put("A", [U("Uno", "A", "A1")]);       // la categoria A ora ha una frase sola: Due si spegne, B resta com'è
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var r = await J(res);
        Assert.Equal(1, r.GetProperty("deactivated").GetInt32());
        var units = await Units();
        Assert.False(units.Single(u => u.Text == "Due").Active);
        Assert.True(units.Single(u => u.Text == "Tre").Active);
        Assert.True(units.Single(u => u.Text == "Uno").Active);
    }

    [Fact]
    public async Task La_soglia_di_meta_si_conta_dentro_la_categoria()
    {
        await Put(null, [U("Uno", "A", "A1"), U("Due", "A", "A2"), U("Tre", "A", "A3"), U("Quattro", "B", "B1"), U("Cinque", "B", "B2"),
            U("Sei", "B", "B3"), U("Sette", "B", "B4"), U("Otto", "B", "B5"), U("Nove", "B", "B6"), U("Dieci", "B", "B7")]);

        // Spegnere 2 di 3 in A è più di metà della categoria (anche se è poco su 10 in tutto).
        var res = await Put("A", [U("Uno", "A", "A1")]);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("too_many_removed", (await J(res)).GetProperty("error").GetString());
        Assert.All((await Units()).Where(u => u.Section == "A"), u => Assert.True(u.Active));

        Assert.Equal(HttpStatusCode.Conflict, (await Put("A", [U("Uno", "A", "A1")], force: true)).StatusCode);      // col token non si forza
    }

    [Fact]
    public async Task Una_categoria_non_porta_frasi_o_chiavi_di_un_altra()
    {
        await Put(null, [U("Uno", "A", "A1"), U("Tre", "B", "B1")]);

        var otherSection = await Put("A", [U("Uno", "A", "A1"), U("Nuova", "B", "B9")]);
        Assert.Equal(HttpStatusCode.BadRequest, otherSection.StatusCode);

        var sameText = await Put("A", [U("Tre", "A", "A7")]);        // «Tre» sta in B
        Assert.Equal(HttpStatusCode.BadRequest, sameText.StatusCode);

        var sameKey = await Put("A", [U("Quattro", "A", "B1")]);     // la chiave B1 è di un'unità di B
        Assert.Equal(HttpStatusCode.BadRequest, sameKey.StatusCode);
        Assert.True((await Units()).Single(u => u.Text == "Tre").Active);
    }

    [Fact]
    public async Task La_categoria_si_applica_anche_a_frasi_senza_categoria_nel_corpo()
    {
        var res = await Put("Spesa", [new { text = "Latte", context = "", section = (string?)null, note = (string?)null, priority = 1, keys = new[] { new { app = "ionic", key = "SPESA.MILK" } } }]);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("Spesa", (await Units()).Single().Section);
    }

    [Fact]
    public async Task Senza_categoria_il_comportamento_e_quello_di_prima()
    {
        await Put(null, [U("Uno", "A", "A1"), U("Due", "B", "B1"), U("Tre", "B", "B2")]);
        var res = await Put(null, [U("Due", "B", "B1"), U("Tre", "B", "B2")]);       // Uno sparisce
        Assert.Equal(1, (await J(res)).GetProperty("deactivated").GetInt32());
        Assert.False((await Units()).Single(u => u.Text == "Uno").Active);
    }

    [Fact]
    public async Task Dove_compare_e_limite_di_spazio_si_salvano_e_si_aggiornano()
    {
        await Put("A", [U("Invia", "A", "A1", "una conversazione, in basso a destra", 10)]);
        var u = (await Units()).Single();
        Assert.Equal("una conversazione, in basso a destra", u.Screen);
        Assert.Equal(10, u.MaxLength);

        await Put("A", [U("Invia", "A", "A1")]);       // senza: tornano nulli, come la nota
        u = (await Units()).Single();
        Assert.Null(u.Screen);
        Assert.Null(u.MaxLength);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public async Task Un_limite_fuori_misura_si_rifiuta(int maxLength)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Put("A", [U("Invia", "A", "A1", null, maxLength)])).StatusCode);
        Assert.Empty(await Units());
    }

    // ---- avanzamento e ordine --------------------------------------------------------------

    private async Task Define(string name, string display, int priority, int? expected = null, string? description = null)
    {
        await using var db = _pg.NewDb();
        db.ProjectSections.Add(new ProjectSection { Id = Guid.NewGuid(), ProjectId = _projectId, Name = name, DisplayName = display, Description = description, Priority = priority, ExpectedCount = expected });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Le_categorie_escono_per_frasi_mancanti_poi_per_priorita_e_in_coda_quelle_in_arrivo()
    {
        await Define("Alfa", "Alfa bella", 10, description: "La prima");
        await Define("Beta", "Beta", 50);
        await Define("Gamma", "Gamma", 30);
        await Define("Delta", "Delta", 5, expected: 120);       // in arrivo: nessuna frase
        await Define("Epsilon", "Epsilon", 40, expected: 300);  // in arrivo, più prioritaria di Delta
        await Put(null, [U("a1", "Alfa", "k1"), U("a2", "Alfa", "k2"), U("a3", "Alfa", "k3"),
            U("b1", "Beta", "k4"), U("b2", "Beta", "k5"), U("b3", "Beta", "k6"),
            U("g1", "Gamma", "k7"), U("g2", "Gamma", "k8"),
            U("z1", "Zeta", "k9")]);                             // una categoria non definita: nome com'è, priorità 0
        await Approve("k1"); await Approve("k2"); await Approve("k3");          // Alfa: 0 mancanti
        await Approve("k4");                                                    // Beta: 2 mancanti
        await Approve("k7"); await Approve("k8");                               // Gamma: 0 mancanti (come Alfa, ma priorità 30 contro 10)

        var s = (await Sections()).EnumerateArray().ToList();
        Assert.Equal(["Zeta", "Beta", "Gamma", "Alfa", "Epsilon", "Delta"], s.Select(x => x.GetProperty("name").GetString()));

        var alfa = s[3];
        Assert.Equal("Alfa bella", alfa.GetProperty("displayName").GetString());
        Assert.Equal("La prima", alfa.GetProperty("description").GetString());
        Assert.Equal(0, alfa.GetProperty("missing").GetInt32());
        Assert.False(alfa.GetProperty("upcoming").GetBoolean());
        Assert.Equal(2, s[1].GetProperty("missing").GetInt32());

        var zeta = s[0];
        Assert.Equal("Zeta", zeta.GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, zeta.GetProperty("description").ValueKind);

        var arrivo = s[4];
        Assert.True(arrivo.GetProperty("upcoming").GetBoolean());
        Assert.Equal(0, arrivo.GetProperty("total").GetInt32());
        Assert.Equal(300, arrivo.GetProperty("expected").GetInt32());
        Assert.Equal("Delta", s[5].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Senza_categorie_definite_l_ordine_resta_alfabetico()
    {
        await Put(null, [U("b1", "Verbi", "k1"), U("a1", "Aggettivi", "k2"), U("a2", "Aggettivi", "k3")]);
        var s = (await Sections()).EnumerateArray().ToList();
        Assert.Equal(["Aggettivi", "Verbi"], s.Select(x => x.GetProperty("name").GetString()));
        Assert.All(s, x => Assert.False(x.GetProperty("upcoming").GetBoolean()));
    }

    [Fact]
    public async Task Una_categoria_che_prende_le_prime_frasi_non_e_piu_in_arrivo()
    {
        await Define("Spesa", "Spesa", 10, expected: 285);
        var before = (await Sections()).EnumerateArray().Single();
        Assert.True(before.GetProperty("upcoming").GetBoolean());

        await Put("Spesa", [U("Latte", "Spesa", "SPESA.MILK")]);
        var after = (await Sections()).EnumerateArray().Single();
        Assert.False(after.GetProperty("upcoming").GetBoolean());
        Assert.Equal(1, after.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Una_frase_spenta_in_un_altra_categoria_non_blocca_il_caricamento_e_si_sposta()
    {
        await Put(null, [U("Uno", "A", "A1"), U("Due", "A", "A2"), U("Tre", "B", "B1"), U("Quattro", "B", "B2")]);
        await Put(null, [U("Uno", "A", "A1"), U("Due", "A", "A2"), U("Quattro", "B", "B2")]);     // Tre è spenta (in B)
        var res = await Put("A", [U("Uno", "A", "A1"), U("Due", "A", "A2"), U("Tre", "A", "B1")]);   // Tre passa in A, con la sua chiave
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var tre = (await Units()).Single(u => u.Text == "Tre");
        Assert.True(tre.Active);
        Assert.Equal("A", tre.Section);
        Assert.True((await Units()).Single(u => u.Text == "Quattro").Active);     // B non è stata toccata
    }

    [Fact]
    public async Task Una_categoria_sconosciuta_si_rifiuta_se_il_progetto_ne_ha_di_definite()
    {
        await Define("Spesa", "Spesa", 10, expected: 285);
        var res = await Put("Fantasma", [U("Latte", "Fantasma", "K1")]);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("unknown_section", (await J(res)).GetProperty("error").GetString());
        Assert.Empty(await Units());
        Assert.Equal(HttpStatusCode.OK, (await Put("Spesa", [U("Latte", "Spesa", "K1")])).StatusCode);
    }

    [Fact]
    public async Task Una_categoria_troppo_lunga_si_rifiuta_e_gli_spazi_si_tolgono()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(new string('x', 81), [U("Latte", new string('x', 81), "K1")])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put("  Spesa  ", [U("Latte", "Spesa", "K1")])).StatusCode);
        Assert.Equal("Spesa", (await Units()).Single().Section);
    }

    [Fact]
    public async Task Solo_il_caricamento_completo_cambia_la_revisione_del_catalogo()
    {
        await Put(null, [U("Uno", "A", "A1")]);           // revisione «r1»
        await using (var db = _pg.NewDb()) Assert.Equal("r1", (await db.Projects.SingleAsync(p => p.Id == _projectId)).SourceRevision);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var res = await client.PutAsJsonAsync($"/v1/projects/{_slug}/source?section=A", new { sourceRevision = "r2", units = new[] { U("Uno", "A", "A1") }, existing = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await using (var db = _pg.NewDb()) Assert.Equal("r1", (await db.Projects.SingleAsync(p => p.Id == _projectId)).SourceRevision);
    }

    [Fact]
    public async Task Il_database_tiene_il_limite_e_la_lunghezza_della_schermata()
    {
        await Put(null, [U("Uno", "A", "A1")]);
        await using var db = _pg.NewDb();
        await Assert.ThrowsAsync<DbUpdateException>(async () =>
        {
            var u = await db.Units.SingleAsync(x => x.ProjectId == _projectId);
            u.MaxLength = 0;
            await db.SaveChangesAsync();
        });
        await using var db2 = _pg.NewDb();
        await Assert.ThrowsAsync<DbUpdateException>(async () =>
        {
            var u = await db2.Units.SingleAsync(x => x.ProjectId == _projectId);
            u.Screen = new string('s', 301);
            await db2.SaveChangesAsync();
        });
    }

    // ---- la migration ----------------------------------------------------------------------

    [Fact]
    public async Task La_migration_semina_le_categorie_di_Macondo()
    {
        await using var db = _pg.NewDb();
        var s = await db.ProjectSections.AsNoTracking().Where(x => x.ProjectId == MacondoSections.ProjectId).ToListAsync();
        Assert.Equal(MacondoSections.Seed.Length, s.Count);
        Assert.Equal(["Accesso", "Chat", "Home", "Menu", "Parole comuni"], s.Where(x => x.ExpectedCount is null).Select(x => x.Name).Order());
        Assert.Equal("Menu e bottoni", s.Single(x => x.Name == "Menu").DisplayName);
        // «Parole comuni» ha la sua descrizione e «Menu e bottoni» non la ripete
        Assert.Equal("Le parole che tornano in tutta l'app: Salva, Annulla, Chiudi.", s.Single(x => x.Name == "Parole comuni").Description);
        Assert.DoesNotContain("Salva", s.Single(x => x.Name == "Menu").Description);
        Assert.All(s, x => Assert.False(string.IsNullOrWhiteSpace(x.Description)));
        Assert.DoesNotContain(s, x => x.Name.Contains("Business", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(s.Count, s.Select(x => x.Name).Distinct().Count());
        Assert.Equal(1323, s.Single(x => x.Name == "Impostazioni").ExpectedCount);
        // le otto «in arrivo» in vista: ci sono Notifiche e Promemoria
        var inVista = s.Where(x => x.ExpectedCount is not null).OrderByDescending(x => x.Priority).Take(8).Select(x => x.Name).ToList();
        Assert.Contains("Notifiche", inVista);
        Assert.Contains("Promemoria", inVista);
    }
}
