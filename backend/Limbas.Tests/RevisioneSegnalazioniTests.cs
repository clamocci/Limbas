// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Segnalazioni per curatori e amministratore, il numero delle cose da fare e «Togli» (anche dopo un ricaricamento dei dati). Dati [ESEMPIO].</summary>
[Collection("pg-cultura")]
public class RevisioneSegnalazioniTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("limbas-togli-").FullName;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _run = Guid.NewGuid().ToString("N")[..8];

    public RevisioneSegnalazioniTests(PostgresFixture pg)
    {
        _pg = pg;
        using (var db = pg.NewDb())
        {
            db.Database.ExecuteSqlRaw("TRUNCATE limbas.culture_lines, limbas.culture_items, limbas.culture_authors CASCADE");
            db.Curators.ExecuteDelete();
            db.Proposals.Where(p => p.Status == ProposalStatus.Pending).ExecuteUpdate(u => u.SetProperty(p => p.Status, ProposalStatus.Withdrawn));
            db.Reports.ExecuteDelete();
        }
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:PublicPerMinute"] = "100000",
                ["RateLimits:AuthPerHour"] = "1000", ["Public:CacheSeconds"] = "0",
            }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }

    private async Task<HttpClient> SignIn(string tag, string[]? curator = null, bool admin = false)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        foreach (var l in curator ?? []) db.Curators.Add(new Curator { UserId = id, LanguageCode = l });
        await db.SaveChangesAsync();
        if (admin) await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        return c;
    }

    private static async Task<JsonElement> Get(HttpClient c, string url) => await c.GetFromJsonAsync<JsonElement>(url);
    private static async Task<int> Total(HttpClient c) => (await Get(c, "/v1/review/count")).GetProperty("total").GetInt32();
    private static Task<HttpResponseMessage> Remove(HttpClient c, string url) => c.PostAsJsonAsync(url, new { reason = "Di prova." });

    private async Task LoadCulture(string id)
    {
        var path = Path.Combine(_dir, "cultura.json");
        await File.WriteAllTextAsync(path, $$"""
            {"fonte":{"autore":"[ESEMPIO] Autore","opera":"[ESEMPIO] Opera","anno":1894,"licenza":"pubblico dominio","copia":"https://esempio.invalid/copia"},
             "elementi":[{"id":"{{id}}","tipo":"filastrocca","titolo":"[ESEMPIO] Filastrocca","lingua":"nuorese","paese":"Nuoro","quando":"31 dicembre",
               "anteprima":"[ESEMPIO] anteprima","versi":[["[ESEMPIO] primo verso","[ESEMPIO] prima riga"]],
               "fonte":{"pagina":1,"immagine":"https://esempio.invalid/p"},"verificato":true}]}
            """);
        await using var db = _pg.NewDb();
        await new CultureLoader(db, TimeProvider.System).LoadAsync(path);
    }

    [Fact]
    public async Task Le_segnalazioni_di_cultura_le_vedono_il_curatore_e_l_amministratore_e_si_contano()
    {
        var id = "prova-" + _run;
        await LoadCulture(id);
        var persona = await SignIn("persona");
        var curatore = await SignIn("cura", ["nuorese"]);
        var altro = await SignIn("altro", ["sdc"]);
        var admin = await SignIn("capo", admin: true);
        Assert.Equal(HttpStatusCode.NoContent, (await persona.PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "spelling", note = "[ESEMPIO] nota" })).StatusCode);

        foreach (var chi in new[] { curatore, admin })
        {
            var items = (await Get(chi, "/v1/review/culture/reports?language=nuorese")).GetProperty("items");
            Assert.Equal(id, items[0].GetProperty("id").GetString());
            Assert.Equal(1, await Total(chi));
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await altro.GetAsync("/v1/review/culture/reports?language=nuorese")).StatusCode);
        Assert.Equal(0, await Total(altro));
        Assert.Equal(0, await Total(persona));
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().GetAsync("/v1/review/count")).StatusCode);
        var lingua = (await Get(admin, "/v1/review/summary")).GetProperty("languages").EnumerateArray().Single();
        Assert.False(lingua.GetProperty("curator").GetBoolean());
        Assert.Equal(1, lingua.GetProperty("cultureReports").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/v1/review/culture/{id}/reports/close", null)).StatusCode);
        Assert.Equal(0, await Total(curatore));
    }

    [Fact]
    public async Task Un_pezzo_dei_file_tolto_non_torna_col_ricaricamento()
    {
        var id = "prova-" + _run;
        await LoadCulture(id);
        var persona = await SignIn("persona");
        var altro = await SignIn("altro", ["sdc"]);
        var curatore = await SignIn("cura", ["nuorese"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await Remove(persona, $"/v1/review/culture/{id}/remove")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Remove(altro, $"/v1/review/culture/{id}/remove")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await curatore.PostAsJsonAsync($"/v1/review/culture/{id}/remove", new { reason = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Remove(curatore, $"/v1/review/culture/{id}/remove")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/culture/{id}")).StatusCode);
        Assert.Equal("removed", (await Get(curatore, $"/v1/review/culture/{id}")).GetProperty("status").GetString());

        await LoadCulture(id);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/culture/{id}")).StatusCode);
        await using var db = _pg.NewDb();
        Assert.False((await db.CultureItems.SingleAsync(i => i.Id == id)).Active);
        Assert.Equal(1, await db.StaffActions.CountAsync(a => a.Kind == StaffActionKinds.CultureRemoved && a.Detail!.Contains("Filastrocca")
            && a.At > DateTimeOffset.UtcNow.AddMinutes(-1) && db.Curators.Any(c => c.UserId == a.ActorId)));
    }

    [Fact]
    public async Task Correggi_cambia_solo_cio_che_si_manda_chiude_le_segnalazioni_e_il_ricaricamento_non_la_disfa()
    {
        var id = "prova-" + _run;
        await LoadCulture(id);
        var persona = await SignIn("persona");
        var curatore = await SignIn("cura", ["nuorese"]);
        var altro = await SignIn("altro", ["sdc"]);
        var admin = await SignIn("capo", admin: true);
        var url = $"/v1/review/culture/{id}/correct";
        var fix = new { lines = new[] { new { role = "verse", position = 1, translation = "[ESEMPIO] riga corretta" } } };

        // Senza segnalazioni aperte non c'è niente da correggere da qui.
        Assert.Equal(HttpStatusCode.Conflict, (await curatore.PostAsJsonAsync(url, fix)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await persona.PostAsJsonAsync($"/v1/culture/{id}/report", new { reason = "spelling" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await persona.PostAsJsonAsync(url, fix)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await altro.PostAsJsonAsync(url, fix)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(url, fix)).StatusCode);

        // Una riga che non c'è, o nessun cambiamento: non si salva e la segnalazione resta aperta.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await curatore.PostAsJsonAsync(url, new { lines = new[] { new { role = "verse", position = 9, text = "x" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await curatore.PostAsJsonAsync(url, new { title = "[ESEMPIO] Filastrocca" })).StatusCode);
        Assert.Equal(1, await Total(curatore));

        Assert.Equal(HttpStatusCode.NoContent, (await curatore.PostAsJsonAsync(url, fix)).StatusCode);
        Assert.Equal(0, await Total(curatore));
        await LoadCulture(id);
        var verse = (await Get(NewClient(), $"/v1/culture/{id}")).GetProperty("verses")[0];
        Assert.Equal("[ESEMPIO] primo verso", verse.GetProperty("text").GetString());
        Assert.Equal("[ESEMPIO] riga corretta", verse.GetProperty("translation").GetString());
        await using var db = _pg.NewDb();
        Assert.NotNull((await db.CultureItems.SingleAsync(i => i.Id == id)).CorrectedAt);
        Assert.Equal("kept", (await db.CultureReports.SingleAsync(r => r.ItemId == id)).Outcome);
        Assert.Equal(1, await db.StaffActions.CountAsync(a => a.Kind == StaffActionKinds.CultureCorrected && a.Detail!.Contains(id)));
    }

    [Fact]
    public async Task Togliere_una_parola_spegne_l_unita_con_le_sue_forme_e_il_caricamento_non_la_riaccende()
    {
        var word = "esempio" + new string([.. _run.Select(ch => (char)('a' + Convert.ToInt32(ch.ToString(), 16)))]);
        var lemmi = Path.Combine(_dir, "lemmi.tsv");
        await File.WriteAllTextAsync(lemmi, $"posizione\tlemma\tcategoria\n1\t{word}\tnome m\n");
        var forme = Path.Combine(_dir, "forme.tsv");
        async Task Load()
        {
            await using var db = _pg.NewDb();
            await new WordLoader(db, new SourceImporter(db, TimeProvider.System)).LoadAsync(lemmi);
        }
        await Load();
        Guid unit;
        await using (var db = _pg.NewDb())
        {
            unit = await db.Units.Where(u => u.Text == word).Select(u => u.Id).SingleAsync();
            foreach (var language in new[] { "nuorese", "sdc" })
                db.Proposals.Add(new Proposal
                {
                    Id = Guid.NewGuid(), UnitId = unit, LanguageCode = language, Text = "[ESEMPIO] " + language, IsVariant = true,
                    Origin = ProposalOrigin.Import, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow, DecidedAt = DateTimeOffset.UtcNow,
                    License = FormLicenses.Reserved, Source = "[ESEMPIO] volume",
                });
            await db.SaveChangesAsync();
        }
        // Le forme del volume risultano già riviste.
        var page = await Get(NewClient(), $"/v1/word?it={word}");
        Assert.True(page.GetProperty("results")[0].GetProperty("forms")[0].GetProperty("credit").GetProperty("reviewed").GetBoolean());

        var curatore = await SignIn("cura", ["nuorese"]);
        var admin = await SignIn("capo", admin: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await Remove(await SignIn("persona"), $"/v1/units/{unit}/remove")).StatusCode);
        var refused = await Remove(curatore, $"/v1/units/{unit}/remove");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("other_languages", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await Remove(admin, $"/v1/units/{unit}/remove")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Remove(admin, $"/v1/units/{unit}/remove")).StatusCode);

        await Load();
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/word?it={word}")).StatusCode);
        await using var after = _pg.NewDb();
        Assert.False((await after.Units.SingleAsync(u => u.Id == unit)).Active);
        Assert.Equal([ProposalStatus.Removed, ProposalStatus.Removed], await after.Proposals.Where(p => p.UnitId == unit).Select(p => p.Status).ToListAsync());
        Assert.True(await after.StaffActions.AnyAsync(a => a.Kind == StaffActionKinds.WordRemoved && a.Detail == $"«{word}»" && a.Reason == "Di prova."));

        // Una proposta in attesa della propria lingua non basta a togliere la parola di tutti.
        // Sta dopo il caricamento: l'elenco di prova ha una parola sola e con un'altra accesa si fermerebbe.
        Guid altra;
        await using (var db = _pg.NewDb())
        {
            var origine = await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit);
            altra = Guid.NewGuid();
            db.Units.Add(new Unit { Id = altra, ProjectId = origine.ProjectId, Text = word + "due", Context = origine.Context, Active = true });
            db.Proposals.Add(new Proposal
            {
                Id = Guid.NewGuid(), UnitId = altra, LanguageCode = "nuorese", Text = "[ESEMPIO] in attesa", IsVariant = true,
                Origin = ProposalOrigin.Import, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await Remove(curatore, $"/v1/units/{altra}/remove")).StatusCode);
    }
}
