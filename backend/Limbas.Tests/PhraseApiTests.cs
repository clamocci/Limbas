// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Api.Endpoints;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>«Frasi e proverbi»: fonte e permesso, revisione, «lo stesso, altrove», frasi di tutti i giorni. Dati di esempio, mai veri.</summary>
[Collection("pg")]
public class PhraseApiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly string _audio = Directory.CreateTempSubdirectory("limbas-frasi-").FullName;
    private readonly WebApplicationFactory<Program> _on, _off;

    public PhraseApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _on = Factory(publish: true);
        _off = Factory(publish: false);
        _ = _on.Server;
        Clean();
        using var db = pg.NewDb();
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending).ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
        db.Curators.ExecuteDelete();
    }

    private WebApplicationFactory<Program> Factory(bool publish, string perHour = "60") => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
            ["RateLimits:PublicPerMinute"] = "1000", ["Public:CacheSeconds"] = "0",
            ["Audio:StoragePath"] = _audio, ["Voices:Publish"] = publish ? "true" : "false", ["RateLimits:VoicePostPerHour"] = perHour,
        }));
        b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
    });

    /// <summary>Il database è condiviso: i due progetti di «Frasi e proverbi» tornano vuoti.</summary>
    private void Clean()
    {
        using var db = _pg.NewDb();
        var units = db.Units.Where(u => u.ProjectId == PhraseProjects.SayingsId || u.ProjectId == PhraseProjects.DailyId).Select(u => u.Id).ToList();
        var forms = db.Proposals.Where(p => units.Contains(p.UnitId)).Select(p => p.Id).ToList();
        db.Reports.Where(r => forms.Contains(r.ProposalId)).ExecuteDelete();
        db.Recordings.Where(r => forms.Contains(r.ProposalId) || forms.Contains(r.SubmittedProposalId)).ExecuteDelete();
        db.ProposalEvents.Where(e => forms.Contains(e.ProposalId)).ExecuteDelete();
        db.Proposals.Where(p => forms.Contains(p.Id) && p.OriginalProposalId != null).ExecuteDelete();
        db.Proposals.Where(p => forms.Contains(p.Id)).ExecuteDelete();
        db.Units.Where(u => units.Contains(u.Id)).ExecuteDelete();
        db.BookPermissions.ExecuteDelete();
    }

    public void Dispose()
    {
        Clean();
        _on.Dispose();
        _off.Dispose();
        Directory.Delete(_audio, recursive: true);
    }

    [Fact]
    public async Task I_modi_di_dire_del_volume_riservato_entrano_marcati_si_fermano_in_produzione_e_si_escludono()
    {
        // Testi inventati: quelli del volume non stanno nel repository.
        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "tipo\ttesto\titaliano\tpagina\n"
            + "idiom\t[ESEMPIO] primo!\t[ESEMPIO] vuol dire uno (così).\t72\n"
            + "idiom\t[ESEMPIO] secondo.\t[ESEMPIO] vuol dire due.\t73\n");
        async Task<T> Load<T>(Func<WordLoader, Task<T>> run)
        {
            await using var db = _pg.NewDb();
            return await run(new WordLoader(db, new SourceImporter(db, TimeProvider.System)));
        }

        var no = await Assert.ThrowsAsync<SourceException>(() => Load(l => l.LoadSayingsAsync(file, "sdc", allowReserved: false)));
        Assert.Equal("reserved_not_allowed", no.Code);
        Assert.Equal(2, (await Load(l => l.LoadSayingsAsync(file, "sdc"))).Added);
        Assert.Equal(new WordLoader.FormsResult(0, 2, 0), await Load(l => l.LoadSayingsAsync(file, "sdc")));

        var c = NewClient();
        var sayings = (await Get(c, "/v1/phrases")).GetProperty("sayings").EnumerateArray().ToList();
        // Nell'ordine del libro, con fonte e pagina, senza paese e senza permesso.
        Assert.Equal(["[ESEMPIO] primo!", "[ESEMPIO] secondo."], sayings.Select(x => x.GetProperty("text").GetString()));
        var form = sayings[0].GetProperty("forms")[0];
        Assert.Equal(JsonValueKind.Null, form.GetProperty("place").ValueKind);
        Assert.Equal(FormLicenses.Reserved, form.GetProperty("credit").GetProperty("license").GetString());
        Assert.Equal("standard ortografico del sassarese, pagina 72", form.GetProperty("credit").GetProperty("sources")[0].GetProperty("name").GetString());
        Assert.Equal("book", sayings[0].GetProperty("sources")[0].GetProperty("kind").GetString());
        var found = (await Get(c, "/v1/search?q=vuol dire uno")).GetProperty("sayings")[0];
        Assert.Equal(FormLicenses.Reserved, found.GetProperty("credit").GetProperty("license").GetString());
        // La collezione condivide il database: qui contano solo i modi di dire.
        await using (var db = _pg.NewDb()) await db.Proposals.Where(p => p.License != null && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded)
            && !db.Sayings.Any(d => d.ProposalId == p.Id)).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, ProposalStatus.Withdrawn));
        await using (var db = _pg.NewDb())
        {
            Assert.All(await db.Sayings.ToListAsync(), d => Assert.Null(d.Copy));
            Assert.Empty(await db.BookPermissions.ToListAsync());
            Assert.Equal(2, await ReservedForms.CountAsync(db));
        }

        WebApplicationFactory<Program> Production() => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:LimbasDb", _pg.ConnectionString);
            b.UseSetting("Database:MigrateOnStartup", "true");
            b.UseSetting("Web:BaseUrl", "https://limbas.example");
        });
        using (var blocked = Production())
            Assert.Contains("riservata", Assert.Throws<InvalidOperationException>(() => blocked.CreateClient()).Message);
        await using (var db = _pg.NewDb()) Assert.Equal(2, await ReservedForms.ExcludeAsync(db));
        using (var ok = Production()) ok.CreateClient();

        Assert.Empty((await Get(c, "/v1/phrases")).GetProperty("sayings").EnumerateArray());
        Assert.Equal(0, (await Load(l => l.LoadSayingsAsync(file, "sdc"))).Added);      // ciò che è tolto non torna
        File.Delete(file);
    }

    [Fact]
    public async Task La_home_mette_in_vetrina_un_modo_di_dire_approvato_altrimenti_una_frase_altrimenti_niente()
    {
        var c = NewClient();
        async Task<JsonElement> Showcase() => (await Get(c, "/v1/home")).GetProperty("phrase");
        Assert.Equal(JsonValueKind.Null, (await Showcase()).ValueKind);

        var phrase = new Unit { Id = Guid.NewGuid(), ProjectId = PhraseProjects.DailyId, Text = "[ESEMPIO] come va?", Section = "Salutare" };
        var now = DateTimeOffset.UtcNow;
        var form = new Proposal
        {
            Id = Guid.NewGuid(), UnitId = phrase.Id, LanguageCode = "sdc", Text = "[ESEMPIO] frase", Origin = ProposalOrigin.Import,
            Status = ProposalStatus.Pending, CreatedAt = now, IsVariant = true,
        };
        await using (var db = _pg.NewDb())
        {
            db.Units.Add(phrase);
            db.Proposals.Add(form);
            await db.SaveChangesAsync();
        }
        Assert.Equal(JsonValueKind.Null, (await Showcase()).ValueKind);     // in attesa: non si mostra
        await using (var db = _pg.NewDb())
            await db.Proposals.Where(p => p.Id == form.Id).ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, ProposalStatus.Approved).SetProperty(p => p.DecidedAt, now));
        var daily = await Showcase();
        Assert.Equal("daily", daily.GetProperty("kind").GetString());
        Assert.Equal(phrase.Id, daily.GetProperty("id").GetGuid());
        Assert.Equal("[ESEMPIO] come va?", daily.GetProperty("italian").GetString());

        var file = Path.GetTempFileName();
        await File.WriteAllTextAsync(file, "tipo\ttesto\titaliano\tpagina\nidiom\t[ESEMPIO] vetrina.\t[ESEMPIO] in italiano.\t72\n");
        await using (var db = _pg.NewDb()) await new WordLoader(db, new SourceImporter(db, TimeProvider.System)).LoadSayingsAsync(file, "sdc");
        File.Delete(file);
        var saying = await Showcase();
        Assert.Equal("idiom", saying.GetProperty("kind").GetString());
        Assert.Equal("[ESEMPIO] vetrina.", saying.GetProperty("text").GetString());
        Assert.Equal("[ESEMPIO] in italiano.", saying.GetProperty("italian").GetString());
        Assert.Equal(FormLicenses.Reserved, saying.GetProperty("credit").GetProperty("license").GetString());
        // L'id è quello della sua pagina.
        Assert.Equal("approved", (await Get(c, $"/v1/phrases/saying/{saying.GetProperty("id").GetGuid()}")).GetProperty("status").GetString());
    }

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient NewClient(WebApplicationFactory<Program>? f = null) { var c = (f ?? _on).CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private async Task<JsonElement> Get(HttpClient c, string url) => await J(await c.GetAsync(url));

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag, string[]? curator = null, bool admin = false, WebApplicationFactory<Program>? su = null)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient(su);
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        foreach (var l in curator ?? []) db.Curators.Add(new Curator { UserId = id, LanguageCode = l });
        if (admin) await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        await db.SaveChangesAsync();
        return (c, id);
    }

    /// <summary>Un fischio di prova: si genera con ffmpeg nel formato chiesto.</summary>
    private byte[] Sound(double seconds = 1, string extension = "wav", string[]? codec = null)
    {
        var path = Path.Combine(_audio, $"src-{Guid.NewGuid():N}.{extension}");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true };
        foreach (var a in new[] { "-loglevel", "error", "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}", "-metadata", "title=SEGRETO" }
                     .Concat(codec ?? []).Concat(["-y", path]))
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        var bytes = File.ReadAllBytes(path);
        File.Delete(path);
        return bytes;
    }

    private Task<HttpResponseMessage> Saying(HttpClient c, string text = "[ESEMPIO] detto", string place = "Sassari", string source = "heard",
        string? copy = null, Guid? sameAs = null, byte[]? audio = null, string meaning = "[ESEMPIO] significato")
    {
        var form = new MultipartFormDataContent();
        void Add(string name, string? value) { if (value is not null) form.Add(new StringContent(value), name); }
        Add("kind", "proverb"); Add("comune", place); Add("language", "sdc"); Add("text", text); Add("meaning", meaning);
        Add("literal", "[ESEMPIO] parola per parola"); Add("source", source); Add("copy", copy); Add("sameAs", sameAs?.ToString());
        if (source == "book") { Add("title", "[ESEMPIO] Libro"); Add("author", "[ESEMPIO] Autrice"); Add("page", "12"); }
        if (audio is not null)
        {
            Add("speaker", "self"); Add("adult", "true"); Add("agreed", "false"); Add("consentVersion", VoiceEndpoints.ConsentVersion);
            var file = new ByteArrayContent(audio);
            file.Headers.ContentType = new MediaTypeHeaderValue("audio/webm");
            form.Add(file, "audio", "voce.webm");
        }
        return c.PostAsync("/v1/sayings", form);
    }

    private async Task<Guid> Sent(HttpClient c, string text = "[ESEMPIO] detto", string place = "Sassari", Guid? sameAs = null, byte[]? audio = null)
    {
        var r = await Saying(c, text, place, sameAs: sameAs, audio: audio);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await J(r)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> Approve(HttpClient curator, Guid id, object? body = null) =>
        curator.PostAsJsonAsync($"/v1/proposals/{id}/approve", body ?? new { });

    private async Task<Guid> UnitOf(Guid proposal)
    {
        await using var db = _pg.NewDb();
        return await db.Proposals.Where(p => p.Id == proposal).Select(p => p.UnitId).SingleAsync();
    }

    private static async Task<string?> Error(HttpResponseMessage r) => (await J(r)).GetProperty("error").GetString();

    // ---- prove ----------------------------------------------------------------------------

    [Fact]
    public async Task Anche_i_proverbi_hanno_il_tetto_dei_tentativi()
    {
        using var stretto = Factory(publish: true, perHour: "2");
        var (client, _) = await SignIn("autore", su: stretto);

        // Anche i tentativi rifiutati contano.
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Saying(client, source: "book")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Saying(client)).StatusCode);
    }

    [Fact]
    public async Task Da_un_libro_senza_sapere_se_si_puo_copiare_non_entra()
    {
        var (author, _) = await SignIn("autore");
        foreach (var copy in new[] { null, "unknown" })
        {
            var r = await Saying(author, source: "book", copy: copy);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
            Assert.Equal("copy_blocked", await Error(r));
        }
        await using var db = _pg.NewDb();
        Assert.False(await db.Units.AnyAsync(u => u.ProjectId == PhraseProjects.SayingsId));
    }

    [Fact]
    public async Task Col_permesso_scritto_si_approva_solo_dopo_che_l_amministratore_lo_ha_registrato()
    {
        var (author, _) = await SignIn("autore");
        var (curator, _) = await SignIn("curatore", ["sdc"]);
        var (admin, _) = await SignIn("admin", admin: true);
        var sent = await J(await Saying(author, source: "book", copy: "permission"));
        var id = sent.GetProperty("id").GetGuid();

        var queue = await Get(curator, "/v1/review?language=sdc&project=proverbi");
        var saying = queue.GetProperty("proposals")[0].GetProperty("saying");
        Assert.False(saying.GetProperty("permission").GetBoolean());
        Assert.Equal("", queue.GetProperty("unit").GetProperty("context").GetString());

        var refused = await Approve(curator, id);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("permission_missing", await Error(refused));

        var book = new { title = "[esempio] LIBRO", author = "[ESEMPIO]  Autrice", note = "[ESEMPIO] lettera dell'editore" };
        Assert.Equal(HttpStatusCode.Forbidden, (await curator.PostAsJsonAsync("/v1/admin/book-permissions", book)).StatusCode);
        var asked = await Get(admin, "/v1/admin/book-permissions");
        Assert.Equal(1, asked.GetProperty("waiting")[0].GetProperty("count").GetInt32());
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/v1/admin/book-permissions", book)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/v1/admin/book-permissions", book)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Approve(curator, id)).StatusCode);

        var page = await Get(NewClient(), $"/v1/phrases/saying/{id}");
        Assert.Equal("[ESEMPIO] Libro", page.GetProperty("saying").GetProperty("sources")[0].GetProperty("bookTitle").GetString());
    }

    [Fact]
    public async Task In_attesa_lo_vede_solo_chi_l_ha_mandato_e_di_qui_non_si_sfoglia()
    {
        var (author, _) = await SignIn("autore");
        var (other, _) = await SignIn("altro");
        var id = await Sent(author);

        var mine = await Get(author, $"/v1/phrases/saying/{id}");
        Assert.Equal("pending", mine.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/v1/phrases/saying/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/phrases/saying/{id}")).StatusCode);
        Assert.Equal(0, (await Get(NewClient(), "/v1/phrases")).GetProperty("sayings").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/v1/projects/proverbi/next?language=sdc")).StatusCode);

        // Le strade delle parole non servono a saltare significato e fonte.
        var unit = await UnitOf(id);
        var around = await other.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language = "sdc", text = "[ESEMPIO] altro" });
        Assert.Equal("use_sayings", await Error(around));
        var contributions = await Get(author, "/v1/me/proposals");
        Assert.Equal("", contributions[0].GetProperty("context").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Saying(author)).StatusCode);
    }

    [Fact]
    public async Task L_autore_di_un_modo_di_dire_in_attesa_riascolta_solo_la_propria_voce()
    {
        var (author, authorId) = await SignIn("autore");
        var (_, otherId) = await SignIn("altro");
        var id = await Sent(author, "[ESEMPIO] detto con voci", audio: Sound());
        await using (var db = _pg.NewDb())
        {
            db.Recordings.Add(new Recording { Id = Guid.NewGuid(), ProposalId = id, SubmittedProposalId = id, AuthorId = otherId, Status = RecordingStatus.Pending, Place = "Sassari",
                ConsentVersion = "x", ConsentAt = DateTimeOffset.UtcNow, DurationMs = 1000, FileName = "altro.opus", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var page = await Get(author, $"/v1/phrases/saying/{id}");
        Assert.Equal(1, page.GetProperty("saying").GetProperty("forms")[0].GetProperty("voices").GetArrayLength());
        _ = authorId;
    }

    [Fact]
    public async Task Approvato_compare_nell_elenco_e_nella_ricerca_la_voce_solo_se_la_pubblicazione_e_accesa()
    {
        var (author, _) = await SignIn("autore");
        var (curator, _) = await SignIn("curatore", ["sdc"]);
        var id = await Sent(author, "[ESEMPIO] Zùcchero sul detto", audio: Sound());
        Assert.Equal(1, (await Get(curator, "/v1/review/summary")).GetProperty("languages")[0].GetProperty("phrases").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await Approve(curator, id, new { voice = "approve", usage = "[ESEMPIO] quando" })).StatusCode);

        var list = (await Get(NewClient(), "/v1/phrases")).GetProperty("sayings");
        Assert.Equal(1, list.GetArrayLength());
        Assert.Equal("[ESEMPIO] quando", list[0].GetProperty("usage").GetString());
        Assert.Equal(1, list[0].GetProperty("forms")[0].GetProperty("voices").GetArrayLength());
        Assert.Equal(0, (await Get(NewClient(_off), "/v1/phrases")).GetProperty("sayings")[0].GetProperty("forms")[0].GetProperty("voices").GetArrayLength());

        // La ricerca della home: senza accenti, nel testo e nel significato.
        foreach (var q in new[] { "zucchero", "significato" })
            Assert.Equal(id, (await Get(NewClient(), $"/v1/search?q={q}")).GetProperty("sayings")[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Lo_stesso_altrove_lo_conferma_il_curatore_e_si_puo_annullare()
    {
        var (author, _) = await SignIn("autore");
        var (curator, _) = await SignIn("curatore", ["sdc"]);
        var first = await Sent(author, "[ESEMPIO] primo detto");
        Assert.Equal(HttpStatusCode.OK, (await Approve(curator, first)).StatusCode);
        var unit = await UnitOf(first);

        // Suggerito da chi manda «come si dice da te»: resta se il curatore non lo stacca.
        var second = await Sent(author, "[ESEMPIO] secondo detto", "Sorso", sameAs: first);
        Assert.Equal(unit, await UnitOf(second));
        var queue = await Get(curator, "/v1/review?language=sdc&project=proverbi");
        Assert.Equal(first, queue.GetProperty("proposals")[0].GetProperty("saying").GetProperty("suggested")[0].GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await Approve(curator, second, new { separate = true })).StatusCode);
        Assert.NotEqual(unit, await UnitOf(second));
        Assert.Equal(HttpStatusCode.NoContent, (await curator.PostAsync($"/v1/proposals/{second}/undo", null)).StatusCode);
        Assert.Equal(unit, await UnitOf(second));
        Assert.Equal(HttpStatusCode.OK, (await Approve(curator, second)).StatusCode);
        var page = await Get(NewClient(), $"/v1/phrases/saying/{first}");
        Assert.Equal(second, page.GetProperty("elsewhere")[0].GetProperty("id").GetGuid());

        // Stesso testo mandato a parte: il curatore lo riconosce e il paese si aggiunge a quello.
        var third = await Sent(author, "[ESEMPIO] primo detto", "Sennori");
        queue = await Get(curator, "/v1/review?language=sdc&project=proverbi");
        var similar = queue.GetProperty("proposals")[0].GetProperty("saying").GetProperty("similar")[0];
        Assert.Equal(unit, similar.GetProperty("unitId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await Approve(curator, third, new { join = unit })).StatusCode);
        var forms = (await Get(NewClient(), $"/v1/phrases/saying/{third}")).GetProperty("saying").GetProperty("forms");
        Assert.Equal(["Sassari", "Sennori"], forms.EnumerateArray().Select(f => f.GetProperty("place").GetString()!).Order().ToArray());

        var history = await Get(curator, $"/v1/proposals/{third}/history");
        Assert.Contains(history.GetProperty("events").EnumerateArray(), e => e.GetProperty("what").GetString() == "joined");
    }

    [Fact]
    public async Task Correggere_la_grafia_conserva_significato_e_fonte()
    {
        var (author, _) = await SignIn("autore");
        var (curator, _) = await SignIn("curatore", ["sdc"]);
        var id = await Sent(author);
        var approved = await J(await Approve(curator, id, new { text = "[ESEMPIO] detto corretto", meaning = "[ESEMPIO] detto meglio" }));
        var correction = approved.GetProperty("approvedId").GetGuid();
        var again = await J(await curator.PostAsJsonAsync($"/v1/proposals/{correction}/correct", new { text = "[ESEMPIO] detto di nuovo" }));
        var page = await Get(NewClient(), $"/v1/phrases/saying/{again.GetProperty("approvedId").GetGuid()}");
        Assert.Equal("[ESEMPIO] detto meglio", page.GetProperty("saying").GetProperty("meaning").GetString());
        Assert.Equal("[ESEMPIO] detto di nuovo", page.GetProperty("saying").GetProperty("text").GetString());
    }

    [Fact]
    public async Task Le_frasi_di_tutti_i_giorni_le_scrive_l_amministratore_e_le_traducono_tutti()
    {
        var (person, _) = await SignIn("persona");
        var (curator, _) = await SignIn("curatore", ["sdc"], admin: true);
        var (soloCuratore, _) = await SignIn("solocur", ["sdc"]);
        var phrase = new { italian = "[ESEMPIO] Quanto costa?", situation = "Al mercato" };
        Assert.Equal(HttpStatusCode.Forbidden, (await person.PostAsJsonAsync("/v1/phrases/daily", phrase)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloCuratore.PostAsJsonAsync("/v1/phrases/daily", phrase)).StatusCode);
        var added = await curator.PostAsJsonAsync("/v1/phrases/daily", phrase);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var unit = (await J(added)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await curator.PostAsJsonAsync("/v1/phrases/daily", phrase)).StatusCode);

        // Una frase intera, più lunga di una parola.
        var long_ = "[ESEMPIO] " + string.Join(' ', Enumerable.Repeat("parola", 20));
        var sent = await person.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language = "sdc", text = long_, comune = "Sorso" });
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var id = (await J(sent)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Approve(curator, id)).StatusCode);

        var word = await Get(NewClient(), $"/v1/phrases/daily/{unit}");
        Assert.Equal("Al mercato", word.GetProperty("results")[0].GetProperty("category").GetString());
        Assert.Equal(long_, word.GetProperty("results")[0].GetProperty("forms")[0].GetProperty("text").GetString());

        // La toglie un curatore solo se le forme sono tutte di lingue sue; sempre con un motivo.
        var (altraLingua, _) = await SignIn("nuor", ["nuorese"]);
        var motivo = new { reason = "Di prova." };
        Assert.Equal(HttpStatusCode.Forbidden, (await person.PostAsJsonAsync($"/v1/phrases/daily/{unit}/remove", motivo)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await altraLingua.PostAsJsonAsync($"/v1/phrases/daily/{unit}/remove", motivo)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await soloCuratore.PostAsJsonAsync($"/v1/phrases/daily/{unit}/remove", new { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await soloCuratore.PostAsJsonAsync($"/v1/phrases/daily/{unit}/remove", motivo)).StatusCode);
        Assert.Equal(0, (await Get(NewClient(), "/v1/phrases")).GetProperty("daily").GetArrayLength());
        // Rimessa: la frase torna, le traduzioni tolte con lei no.
        Assert.Equal(HttpStatusCode.Created, (await curator.PostAsJsonAsync("/v1/phrases/daily", phrase)).StatusCode);
        Assert.Equal(0, (await Get(NewClient(), "/v1/phrases")).GetProperty("daily")[0].GetProperty("forms").GetArrayLength());
        // Senza forme vale per tutte le lingue: un curatore non la toglie, l'amministratore sì.
        Assert.Equal(HttpStatusCode.Forbidden, (await soloCuratore.PostAsJsonAsync($"/v1/phrases/daily/{unit}/remove", motivo)).StatusCode);
    }
}
