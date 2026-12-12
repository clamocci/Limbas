// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Api.Endpoints;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Paese e lingua devono combaciare in ogni scrittura (con le seconde lingue documentate): la regola, l'errore, l'ordine dei controlli.</summary>
[Collection("pg")]
public class PaeseELinguaTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly string _audio = Directory.CreateTempSubdirectory("limbas-paese-").FullName;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _arch = "a" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _app = "m" + Guid.NewGuid().ToString("N")[..10];
    private readonly Guid _archUnit = Guid.NewGuid();
    private readonly Guid _appUnit = Guid.NewGuid();
    private readonly Guid _archId = Guid.NewGuid();

    public PaeseELinguaTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
                ["RateLimits:PublicPerMinute"] = "100000", ["Audio:StoragePath"] = _audio,
            }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _archId, Slug = _arch, Name = "Archivio di prova", AllowsVariants = true, AllLanguages = true });
        var app = new Project { Id = Guid.NewGuid(), Slug = _app, Name = "App di prova" };
        db.Projects.Add(app);
        db.Units.Add(new Unit { Id = _archUnit, ProjectId = _archId, Text = "parola", Context = "nome f" });
        db.Units.Add(new Unit { Id = _appUnit, ProjectId = app.Id, Text = "Ciao" });
        db.SaveChanges();
    }

    public void Dispose() { _factory.Dispose(); Directory.Delete(_audio, recursive: true); }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag, string[]? curator = null)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        foreach (var l in curator ?? []) db.Curators.Add(new Curator { UserId = id, LanguageCode = l });
        await db.SaveChangesAsync();
        return (c, id);
    }

    private static Task<HttpResponseMessage> Propose(HttpClient c, Guid unit, string language, string text, string? comune = null) =>
        c.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language, text, comune });

    private static async Task Mismatch(HttpResponseMessage r, string place, string expected, string language, params string[] accepted)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var j = await J(r);
        Assert.Equal("place_language_mismatch", j.GetProperty("error").GetString());
        Assert.Equal(place, j.GetProperty("place").GetString());
        Assert.Equal(expected, j.GetProperty("expected").GetString());
        Assert.Equal(language, j.GetProperty("language").GetString());
        Assert.Equal(accepted.Length == 0 ? [expected] : accepted, j.GetProperty("accepted").EnumerateArray().Select(a => a.GetString()));
    }

    private async Task<int> Rows(Guid unit) { await using var db = _pg.NewDb(); return await db.Proposals.CountAsync(p => p.UnitId == unit); }

    // ---- la funzione ------------------------------------------------------------------------

    [Fact]
    public void Le_lingue_ammesse_sono_quella_del_comune_piu_le_seconde_e_vuote_dove_non_si_controlla()
    {
        Assert.Equal(["nuorese"], Comuni.AcceptedLanguages("Nuoro"));
        Assert.Equal(["nuorese"], Comuni.AcceptedLanguages(" nuoro "));
        Assert.Equal(["sdc"], Comuni.AcceptedLanguages("Sorso"));
        Assert.Equal(["algherese", "sdc", "src"], Comuni.AcceptedLanguages("Alghero"));
        Assert.Equal(["src", "sdn"], Comuni.AcceptedLanguages("Olbia"));
        Assert.Equal(["src", "sdn"], Comuni.AcceptedLanguages("Golfo Aranci"));
        Assert.Equal(["src", "sdc"], Comuni.AcceptedLanguages("Sennori"));
        Assert.Equal(["sdn"], Comuni.AcceptedLanguages("La Maddalena"));
        Assert.Equal(["sro", "nuorese"], Comuni.AcceptedLanguages("Desulo"));
        Assert.Equal(["sro", "nuorese"], Comuni.AcceptedLanguages("Baunei"));
        Assert.Equal(["sdn"], Comuni.AlsoSpoken("Olbia"));
        Assert.Empty(Comuni.AlsoSpoken("Nuoro"));
        // Paese vuoto, nullo o che non è un comune dell'elenco: nessun controllo.
        Assert.Empty(Comuni.AcceptedLanguages(null));
        Assert.Empty(Comuni.AcceptedLanguages("  "));
        Assert.Empty(Comuni.AcceptedLanguages("Paese inventato"));
    }

    [Fact]
    public void Ogni_seconda_lingua_e_una_delle_sette_e_non_ripete_quella_principale()
    {
        var sette = new[] { "sdc", "algherese", "src", "tabarchino", "sdn", "nuorese", "sro" };
        foreach (var c in Comuni.All)
        {
            var also = Comuni.AlsoSpoken(c.Name);
            Assert.All(also, l => { Assert.Contains(l, sette); Assert.NotEqual(c.Language, l); });
            Assert.Equal(also.Count, also.Distinct().Count());
        }
    }

    // ---- «Aggiungi come si dice» ------------------------------------------------------------

    [Fact]
    public async Task Una_proposta_in_disaccordo_e_422_con_il_corpo_del_contratto_e_non_scrive_niente()
    {
        var (c, _) = await SignIn("a");
        await Mismatch(await Propose(c, _archUnit, "sdc", "[ESEMPIO] uno", "Nuoro"), "Nuoro", "nuorese", "sdc");
        await Mismatch(await Propose(c, _archUnit, "sdc", "[ESEMPIO] uno", " nuoro "), "Nuoro", "nuorese", "sdc");
        Assert.Equal(0, await Rows(_archUnit));
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] uno", "Sorso")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] due")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "nuorese", "[ESEMPIO] tre", "Nuoro")).StatusCode);
        Assert.Equal(3, await Rows(_archUnit));
    }

    [Fact]
    public async Task La_regola_viene_prima_dei_doppioni_il_409_non_la_copre()
    {
        var (c, aId) = await SignIn("a");
        // Una proposta già scritta (in attesa, e una approvata) in disaccordo, nel database: la stessa forma rimandata è 422, non 409.
        await using (var db = _pg.NewDb())
        {
            var now = DateTimeOffset.UtcNow;
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = _archUnit, LanguageCode = "sdc", Text = "[ESEMPIO] stessa", AuthorId = aId, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = now, Place = "Nuoro", IsVariant = true });
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = _archUnit, LanguageCode = "sdc", Text = "[ESEMPIO] approvata", AuthorId = aId, Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = now, DecidedAt = now, Place = "Nuoro", IsVariant = true });
            await db.SaveChangesAsync();
        }
        await Mismatch(await Propose(c, _archUnit, "sdc", "[ESEMPIO] stessa", "Nuoro"), "Nuoro", "nuorese", "sdc");
        await Mismatch(await Propose(c, _archUnit, "sdc", "[ESEMPIO] approvata", "Nuoro"), "Nuoro", "nuorese", "sdc");
        Assert.Equal(2, await Rows(_archUnit));
        // D'accordo il 409 resta quello di sempre.
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] stessa", "Sorso")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] stessa", "Sorso")).StatusCode);
    }

    [Fact]
    public async Task Le_seconde_lingue_documentate_si_accettano_e_le_altre_no()
    {
        var (c, _) = await SignIn("a");
        // Olbia: logudorese nel TSV, e anche gallurese; non sassarese, non nuorese.
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdn", "[ESEMPIO] olbia gallurese", "Olbia")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "src", "[ESEMPIO] olbia logudorese", "Olbia")).StatusCode);
        await Mismatch(await Propose(c, _archUnit, "sdc", "[ESEMPIO] olbia sassarese", "Olbia"), "Olbia", "src", "sdc", "src", "sdn");
        // Nuoro con il sassarese resta rifiutato: nessuna seconda lingua.
        await Mismatch(await Propose(c, _archUnit, "sdc", "[ESEMPIO] nuoro sassarese", "Nuoro"), "Nuoro", "nuorese", "sdc");
        // Sennori anche sorsense, Alghero anche sassarese e logudorese, La Maddalena solo gallurese.
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] sennori", "Sennori")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "sdc", "[ESEMPIO] alghero sdc", "Alghero")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _archUnit, "src", "[ESEMPIO] alghero src", "Alghero")).StatusCode);
        await Mismatch(await Propose(c, _archUnit, "sdc", "[ESEMPIO] maddalena", "La Maddalena"), "La Maddalena", "sdn", "sdc");
    }

    [Fact]
    public async Task Con_la_voce_in_disaccordo_e_422_e_non_lascia_ne_file_ne_righe()
    {
        var (c, _) = await SignIn("a");
        var form = new MultipartFormDataContent
        {
            { new StringContent("sdc"), "language" }, { new StringContent("[ESEMPIO] forma"), "text" }, { new StringContent("Nuoro"), "comune" },
            { new StringContent("self"), "speaker" }, { new StringContent("true"), "adult" }, { new StringContent("false"), "agreed" },
            { new StringContent(VoiceEndpoints.ConsentVersion), "consentVersion" },
        };
        form.Add(new ByteArrayContent([1, 2, 3, 4]), "audio", "voce.webm");
        await Mismatch(await c.PostAsync($"/v1/units/{_archUnit}/proposals/voice", form), "Nuoro", "nuorese", "sdc");
        Assert.Empty(Directory.GetFileSystemEntries(_audio));
        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.Recordings.CountAsync(r => db.Proposals.Any(p => p.Id == r.ProposalId && p.UnitId == _archUnit)));
        Assert.Equal(0, await Rows(_archUnit));
    }

    [Fact]
    public async Task Traduci_Macondo_ignora_il_paese_e_non_lo_controlla()
    {
        var (c, _) = await SignIn("a");
        Assert.Equal(HttpStatusCode.Created, (await Propose(c, _appUnit, "sdc", "[ESEMPIO] Ciao", "Nuoro")).StatusCode);
    }

    // ---- parole e modi di dire --------------------------------------------------------------

    private async Task<HttpResponseMessage> Word(HttpClient c, string language, string? comune, bool audio = false, string text = "[ESEMPIO] parola locale")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(language), "language" }, { new StringContent(text), "text" }, { new StringContent("true"), "none" },
            { new StringContent("nome"), "category" }, { new StringContent("Una cosa [ESEMPIO]."), "meaning" },
        };
        if (comune is not null) form.Add(new StringContent(comune), "comune");
        if (audio)
        {
            form.Add(new StringContent("self"), "speaker"); form.Add(new StringContent("true"), "adult"); form.Add(new StringContent("false"), "agreed");
            form.Add(new StringContent(VoiceEndpoints.ConsentVersion), "consentVersion");
            form.Add(new ByteArrayContent([1, 2, 3, 4]), "audio", "voce.webm");
        }
        return await c.PostAsync("/v1/words", form);
    }

    [Fact]
    public async Task Le_parole_in_disaccordo_sono_422_con_e_senza_voce_e_non_lasciano_file()
    {
        var (c, _) = await SignIn("a");
        await Mismatch(await Word(c, "sdc", "Nuoro"), "Nuoro", "nuorese", "sdc");
        await Mismatch(await Word(c, "sdc", "Nuoro", audio: true), "Nuoro", "nuorese", "sdc");
        Assert.Empty(Directory.GetFileSystemEntries(_audio));
        Assert.Equal(HttpStatusCode.Created, (await Word(c, "sdc", "Sorso", text: "[ESEMPIO] parola uno")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Word(c, "sdc", null, text: "[ESEMPIO] parola due")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Word(c, "sdn", "Olbia", text: "[ESEMPIO] parola tre")).StatusCode);
    }

    private static Task<HttpResponseMessage> Saying(HttpClient c, string language, string comune)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("proverb"), "kind" }, { new StringContent(comune), "comune" }, { new StringContent(language), "language" },
            { new StringContent("[ESEMPIO] un detto " + language + comune), "text" }, { new StringContent("[ESEMPIO] significato"), "meaning" },
            { new StringContent("heard"), "source" },
        };
        return c.PostAsync("/v1/sayings", form);
    }

    [Fact]
    public async Task I_modi_di_dire_in_disaccordo_sono_422()
    {
        var (c, _) = await SignIn("a");
        await Mismatch(await Saying(c, "sdc", "Nuoro"), "Nuoro", "nuorese", "sdc");
        Assert.Equal(HttpStatusCode.Created, (await Saying(c, "sdc", "Sassari")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Saying(c, "sdn", "Olbia")).StatusCode);
    }

    // ---- /v1/comuni ---------------------------------------------------------------------------

    [Fact]
    public async Task L_elenco_dei_comuni_porta_le_seconde_lingue_senza_cambiare_i_campi_di_prima()
    {
        var list = (await J(await _factory.CreateClient().GetAsync("/v1/comuni"))).EnumerateArray().ToList();
        Assert.Equal(Comuni.All.Count, list.Count);
        JsonElement Of(string name) => list.Single(c => c.GetProperty("name").GetString() == name);
        Assert.Equal(["sdn"], Of("Olbia").GetProperty("alsoSpoken").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal("src", Of("Olbia").GetProperty("language").GetString());
        Assert.Equal(0, Of("Nuoro").GetProperty("alsoSpoken").GetArrayLength());
        Assert.All(list, c => { foreach (var f in new[] { "name", "province", "language", "lat", "lon", "alsoSpoken" }) Assert.True(c.TryGetProperty(f, out _)); });
    }

    // ---- il curatore e le proposte già in disaccordo -----------------------------------------

    [Fact]
    public async Task Correggere_e_spostare_una_proposta_vecchia_in_disaccordo_passano()
    {
        var (_, aId) = await SignIn("a");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var other = Guid.NewGuid();
        var toCorrect = Guid.NewGuid();
        var toMove = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            var now = DateTimeOffset.UtcNow;
            db.Units.Add(new Unit { Id = other, ProjectId = _archId, Text = "parola", Context = "nome m" });
            db.Proposals.Add(new Proposal { Id = toCorrect, UnitId = _archUnit, LanguageCode = "sdc", Text = "[ESEMPIO] vecchia uno", AuthorId = aId, Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = now, DecidedAt = now, Place = "Nuoro", IsVariant = true });
            db.Proposals.Add(new Proposal { Id = toMove, UnitId = _archUnit, LanguageCode = "sdc", Text = "[ESEMPIO] vecchia due", AuthorId = aId, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = now, Place = "Nuoro", IsVariant = true });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await cur.PostAsJsonAsync($"/v1/proposals/{toCorrect}/correct", new { text = "[ESEMPIO] vecchia uno corretta" })).StatusCode);
        var move = await cur.PostAsJsonAsync($"/v1/proposals/{toMove}/move", new { unitId = other });
        Assert.True(move.IsSuccessStatusCode, await move.Content.ReadAsStringAsync());
        await using var check = _pg.NewDb();
        Assert.Equal(other, (await check.Proposals.SingleAsync(x => x.Id == toMove)).UnitId);
        Assert.Equal("Nuoro", (await check.Proposals.SingleAsync(x => x.OriginalProposalId == toCorrect)).Place);
    }

    // ---- gli import non applicano la regola -----------------------------------------------------

    [Fact]
    public async Task Gli_import_non_hanno_un_paese_e_non_applicano_la_regola_nemmeno_accanto_a_proposte_in_disaccordo()
    {
        var (_, aId) = await SignIn("a");
        var slug = "i" + Guid.NewGuid().ToString("N")[..10];
        var projectId = Guid.NewGuid();
        var key = "k" + Guid.NewGuid().ToString("N")[..8];
        await using (var db = _pg.NewDb())
        {
            db.Projects.Add(new Project { Id = projectId, Slug = slug, Name = "Import", AllowsVariants = true, AllLanguages = true });
            await db.SaveChangesAsync();
            await new Limbas.Infrastructure.Macondo.SourceImporter(db, TimeProvider.System).ImportAsync(await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId),
                new Limbas.Contracts.SourceUpload("r", [new("[ESEMPIO] ciao", "", "Saluti", null, 1, [new("app", key)])], []), force: true, CancellationToken.None);
            var unit = await db.Units.Where(u => u.ProjectId == projectId).Select(u => u.Id).SingleAsync();
            // Già una proposta in disaccordo sulla stessa parola.
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] vecchia", AuthorId = aId, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow, Place = "Nuoro", IsVariant = true });
            await db.SaveChangesAsync();
            var again = await new Limbas.Infrastructure.Macondo.SourceImporter(db, TimeProvider.System).ImportAsync(await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId),
                new Limbas.Contracts.SourceUpload("r2", [new("[ESEMPIO] ciao", "", "Saluti", null, 1, [new("app", key)])], [new("app", key, "sdc", "[ESEMPIO] ciao importato")]), force: true, CancellationToken.None);
            Assert.Equal(1, again.ExistingImported);
        }
        await using var check = _pg.NewDb();
        var imported = await check.Proposals.SingleAsync(p => p.Text == "[ESEMPIO] ciao importato");
        Assert.Null(imported.Place);
        Assert.Equal("sdc", imported.LanguageCode);
    }

    [Fact]
    public async Task Il_caricamento_delle_forme_scritte_non_ha_un_paese_e_non_applica_la_regola()
    {
        var text = "[ESEMPIO] lemma " + Guid.NewGuid().ToString("N")[..8];
        Guid unit;
        await using (var db = _pg.NewDb())
        {
            var archive = await db.Projects.Where(p => p.Slug == "archivio").Select(p => p.Id).SingleAsync();
            unit = Guid.NewGuid();
            db.Units.Add(new Unit { Id = unit, ProjectId = archive, Text = text, Context = "nome m" });
            await db.SaveChangesAsync();
        }
        var path = Path.Combine(_audio, "forme.tsv");
        await File.WriteAllLinesAsync(path, ["lemma\tcategoria\tforma\tpagina", $"{text}\tnome m\t[ESEMPIO] forma scritta\t12"]);
        await using (var db = _pg.NewDb())
        {
            var loader = new Limbas.Infrastructure.Macondo.WordLoader(db, new Limbas.Infrastructure.Macondo.SourceImporter(db, TimeProvider.System));
            var result = await loader.LoadFormsAsync(path, "sdc");
            Assert.Equal(1, result.Added);
        }
        await using var check = _pg.NewDb();
        var form = await check.Proposals.SingleAsync(p => p.UnitId == unit);
        Assert.Null(form.Place);
        Assert.Equal(ProposalStatus.Approved, form.Status);
    }

    // ---- le parole che hanno già un significato in italiano ----------------------------------------

    [Fact]
    public async Task Una_parola_con_il_suo_significato_in_italiano_in_disaccordo_e_422_e_non_scrive_niente()
    {
        var (c, _) = await SignIn("a");
        var word = "esiste" + Guid.NewGuid().ToString("N")[..8];
        await using (var db = _pg.NewDb())
        {
            db.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = _archId, Text = word, Context = "nome m", Active = true });
            await db.SaveChangesAsync();
        }
        async Task<HttpResponseMessage> Send(string comune)
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent("sdc"), "language" }, { new StringContent("[ESEMPIO] " + comune.ToLowerInvariant()), "text" }, { new StringContent("false"), "none" },
                { new StringContent(word), "italian" }, { new StringContent("nome"), "category" }, { new StringContent(comune), "comune" },
            };
            return await c.PostAsync("/v1/words", form);
        }
        await Mismatch(await Send("Nuoro"), "Nuoro", "nuorese", "sdc");
        await using var db2 = _pg.NewDb();
        Assert.Equal(0, await db2.Proposals.CountAsync(p => p.Text == "[ESEMPIO] nuoro"));
        Assert.Equal(HttpStatusCode.Created, (await Send("Sorso")).StatusCode);
    }

    [Fact]
    public async Task Una_proposta_gia_in_disaccordo_resta_gestibile_dal_curatore_e_le_seconde_lingue_non_avvisano()
    {
        var (a, aId) = await SignIn("a");
        var (cur, _) = await SignIn("cur", ["sdc", "sdn"]);
        var old = Guid.NewGuid();
        var second = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            var now = DateTimeOffset.UtcNow;
            db.Proposals.Add(new Proposal { Id = old, UnitId = _archUnit, LanguageCode = "sdc", Text = "[ESEMPIO] vecchia", AuthorId = aId, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = now, Place = "Nuoro", IsVariant = true });
            db.Proposals.Add(new Proposal { Id = second, UnitId = _archUnit, LanguageCode = "sdn", Text = "[ESEMPIO] gallurese a Olbia", AuthorId = aId, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = now, Place = "Olbia", IsVariant = true });
            await db.SaveChangesAsync();
        }
        // Il curatore vede l'avviso sulla proposta in disaccordo e nessuno su Olbia+gallurese (seconda lingua documentata).
        var queue = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_arch}"));
        Assert.Equal("nuorese", queue.GetProperty("proposals").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == old).GetProperty("placeLanguage").GetString());
        var queueSdn = await J(await cur.GetAsync($"/v1/review?language=sdn&project={_arch}"));
        Assert.Equal(JsonValueKind.Null, queueSdn.GetProperty("proposals").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == second).GetProperty("placeLanguage").ValueKind);
        // Approvare una proposta vecchia in disaccordo resta possibile.
        Assert.Equal(HttpStatusCode.OK, (await cur.PostAsJsonAsync($"/v1/proposals/{old}/approve", new { })).StatusCode);
        await using var check = _pg.NewDb();
        Assert.Equal(ProposalStatus.Approved, (await check.Proposals.SingleAsync(x => x.Id == old)).Status);
    }
}
