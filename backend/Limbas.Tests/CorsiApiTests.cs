// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>I corsi: una scheda compilata è una sola proposta con le sue forme, la scelta del corso segue la forma, le schede non escono in pubblico.</summary>
[Collection("pg")]
public class CorsiApiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private static int _lessons = 1000;
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _tag = new(Guid.NewGuid().ToByteArray().Take(8).Select(b => (char)('a' + b % 26)).ToArray());
    private readonly int _lesson = Interlocked.Increment(ref _lessons);
    private readonly string _dir;

    public CorsiApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000", ["RateLimits:PublicPerMinute"] = "100000" }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        _dir = Path.Combine(Path.GetTempPath(), $"corsi-{_tag}", $"lezione-{_lesson}");
        Directory.CreateDirectory(_dir);
        using var db = pg.NewDb();
        // La coda è per lingua e il database è condiviso: si tolgono le proposte in attesa lasciate dagli altri.
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending).ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
    }

    public void Dispose() { _factory.Dispose(); try { Directory.Delete(Path.GetDirectoryName(_dir)!, true); } catch (IOException) { } }

    // ---- aiuti ----------------------------------------------------------------------------

    private string Cane => _tag + "cane";
    private string Verbo => _tag + "mangiare";
    private string Frase => $"Frase {_tag} di prova?";

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(HttpClient Client, Guid UserId)> SignIn(string tag, string? nickname = null, string[]? curator = null)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = nickname ?? $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        foreach (var l in curator ?? []) db.Curators.Add(new Curator { UserId = id, LanguageCode = l });
        await db.SaveChangesAsync();
        return (c, id);
    }

    /// <summary>Una lezione di prova con una parola che non cambia, un nome, un aggettivo, un verbo e una frase.</summary>
    private async Task<CourseLoader.Result> Load()
    {
        var persons = new[] { ("io", "mangio"), ("tu", "mangi"), ("lui, lei", "mangia"), ("noi", "mangiamo"), ("voi", "mangiate"), ("loro", "mangiano") };
        await File.WriteAllTextAsync(Path.Combine(_dir, "parole.tsv"),
            "tema\tparola\tcategoria\tforme_da_chiedere\n"
            + $"Saluti\t{_tag}ciao\tinteriezione\t\n"
            + $"Animali\t{Cane}\tnome m\til {Cane} / i {_tag}cani\n"
            + $"Com'è\t{_tag}buono\taggettivo\t{_tag}buono / {_tag}buona / {_tag}buoni / {_tag}buone\n");
        await File.WriteAllTextAsync(Path.Combine(_dir, "verbi.tsv"),
            "verbo\tpersona\tpresente\tesempio\n" + string.Concat(persons.Select(p => $"{Verbo}\t{p.Item1}\t{p.Item2}\t*{p.Item2}* qui.\n")));
        await File.WriteAllTextAsync(Path.Combine(_dir, "frasi.tsv"), $"n\tfrase\tsituazione\n1\t{Frase}\tA più persone\n");
        await using var db = _pg.NewDb();
        return await new CourseLoader(db).LoadAsync(_dir);
    }

    private sealed record Cards(Guid Word, Guid Noun, Guid Adjective, Guid Verb, Guid Phrase, Guid ArchiveNoun, Guid ArchiveVerb);

    private async Task<Cards> LoadedCards()
    {
        await using var db = _pg.NewDb();
        var cards = await db.CourseCards.AsNoTracking().Where(c => c.Lesson == _lesson).ToListAsync();
        Guid Of(string kind) => cards.Single(c => c.Kind == kind).UnitId;
        return new Cards(Of("word"), Of("noun"), Of("adjective"), Of("verb"), Of("phrase"),
            cards.Single(c => c.Kind == "noun").WordUnitId!.Value, cards.Single(c => c.Kind == "verb").WordUnitId!.Value);
    }

    private async Task<Guid> PostForms(HttpClient c, Guid unit, object forms, string lang = "sdc", string? comune = null)
    {
        var res = await c.PostAsJsonAsync($"/v1/course/cards/{unit}/proposals", new { language = lang, forms, comune });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return Guid.Parse((await J(res)).GetProperty("id").GetString()!);
    }

    private async Task<Guid> PostText(HttpClient c, Guid unit, string text, string lang = "sdc")
    {
        var res = await c.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language = lang, text });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return Guid.Parse((await J(res)).GetProperty("id").GetString()!);
    }

    private Task<HttpResponseMessage> Approve(HttpClient c, Guid id, object? forms = null, string? text = null) => c.PostAsJsonAsync($"/v1/proposals/{id}/approve", new { text, forms });
    private async Task<Guid> ApproveOk(HttpClient c, Guid id, object? forms = null)
    {
        var res = await Approve(c, id, forms);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return Guid.Parse((await J(res)).GetProperty("approvedId").GetString()!);
    }

    private Task<HttpResponseMessage> Choose(HttpClient c, Guid unit, Guid? proposal, string lang = "sdc") =>
        c.PutAsJsonAsync("/v1/review/course/choice", new { language = lang, unitId = unit, proposalId = proposal });

    private async Task<Guid?> ChoiceOf(Guid unit, string lang = "sdc")
    {
        await using var db = _pg.NewDb();
        return await db.CourseChoices.Where(c => c.UnitId == unit && c.LanguageCode == lang).Select(c => (Guid?)c.ProposalId).SingleOrDefaultAsync();
    }

    private async Task<(int done, int total)> Progress(string lang = "sdc")
    {
        var lessons = await J(await NewClient().GetAsync($"/v1/course/lessons?language={lang}"));
        var l = lessons.EnumerateArray().Single(x => x.GetProperty("lesson").GetInt32() == _lesson);
        return (l.GetProperty("done").GetInt32(), l.GetProperty("total").GetInt32());
    }

    private static readonly object SixForms = new Dictionary<string, string> { ["inf"] = "mandigare", ["1s"] = "mandigo", ["2s"] = "mandigas", ["3s"] = "mandigat", ["1p"] = "mandigamus", ["2p"] = "mandigades", ["3p"] = "mandigant" };

    // ---- caricamento ----------------------------------------------------------------------------

    [Fact]
    public async Task La_lezione_si_carica_in_ordine_e_ricaricata_non_fa_doppioni()
    {
        var first = await Load();
        Assert.Equal(5, first.Cards);
        Assert.Equal(5, first.NewCards);
        Assert.Equal(4, first.NewWords);        // ciao, cane, buono e mangiare non erano nell'archivio
        var second = await Load();
        Assert.Equal(5, second.Cards);
        Assert.Equal(0, second.NewCards);
        Assert.Equal(0, second.NewWords);

        await using var db = _pg.NewDb();
        var cards = await db.CourseCards.Where(c => c.Lesson == _lesson).OrderBy(c => c.Position).ToListAsync();
        Assert.Equal(["word", "noun", "adjective", "verb", "phrase"], cards.Select(c => c.Kind));       // temi, verbi, frasi
        Assert.Equal([1, 2, 3, 4, 5], cards.Select(c => c.Position));
        Assert.Equal(["Saluti", "Animali", "Com'è", "Verbi", "Frasi"], cards.Select(c => c.Theme));
        Assert.Equal("presente", cards[3].Tense);
        Assert.Equal("A più persone", cards[4].Situation);
        Assert.Null(cards[4].WordUnitId);
        // La parola che non cambia usa direttamente l'unità dell'archivio, con la categoria scritta nel file.
        Assert.Equal(cards[0].UnitId, cards[0].WordUnitId);
        var ciao = await db.Units.SingleAsync(u => u.Id == cards[0].UnitId);
        Assert.Equal((WordLoader.ProjectSlug, "interiezione"), ((await db.Projects.SingleAsync(p => p.Id == ciao.ProjectId)).Slug, ciao.Context));
        Assert.Equal(4, await db.CourseFields.CountAsync(f => f.CardId == cards[2].Id));
        Assert.Equal(["1s", "2s", "3s", "1p", "2p", "3p"], (await db.CourseFields.Where(f => f.CardId == cards[3].Id).OrderBy(f => f.Position).ToListAsync()).Select(f => f.Key));
        Assert.Equal(1, await db.Units.CountAsync(u => u.ProjectId == CourseProject.Id && u.Text == Frase));
        Assert.Equal(1, await db.Units.CountAsync(u => u.Text == Cane && u.ProjectId == CourseProject.Id));
        Assert.Equal(1, await db.Units.CountAsync(u => u.Text == Cane && u.ProjectId != CourseProject.Id));
    }

    [Fact]
    public async Task Le_parole_della_lezione_che_non_sono_nell_elenco_non_si_spengono_con_make_parole()
    {
        await Load();
        await using var db = _pg.NewDb();
        var cane = await db.Units.SingleAsync(u => u.Text == Cane && u.ProjectId != CourseProject.Id);
        // Un elenco che ha tutto ciò che c'è già, tranne la parola della lezione.
        var lines = new List<string> { "posizione\tlemma\tcategoria" };
        var active = await db.Units.Where(u => u.ProjectId == cane.ProjectId && u.Active && u.Id != cane.Id).ToListAsync();
        lines.AddRange(active.Select((u, i) => $"{i + 1}\t{u.Text}\t{u.Context}"));
        var file = Path.Combine(_dir, "lemmi.tsv");
        await File.WriteAllLinesAsync(file, lines);
        await using var other = _pg.NewDb();
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WordLoader>().LoadAsync(file);

        await using var check = _pg.NewDb();
        Assert.True((await check.Units.SingleAsync(u => u.Id == cane.Id)).Active);
        // Senza la protezione una parola fuori dall'elenco si spegne: la prova è che le altre restano come sono.
        Assert.Equal(active.Count, await check.Units.CountAsync(u => u.ProjectId == cane.ProjectId && u.Active && u.Id != cane.Id));
    }

    // ---- lezioni e prossima scheda -------------------------------------------------------------

    [Fact]
    public async Task Le_lezioni_sono_pubbliche_con_totale_fatte_e_temi()
    {
        await Load();
        var anon = NewClient();
        var l = (await J(await anon.GetAsync("/v1/course/lessons?language=sdc"))).EnumerateArray().Single(x => x.GetProperty("lesson").GetInt32() == _lesson);
        Assert.Equal(5, l.GetProperty("total").GetInt32());
        Assert.Equal(0, l.GetProperty("done").GetInt32());
        Assert.Equal(["Saluti", "Animali", "Com'è", "Verbi", "Frasi"], l.GetProperty("themes").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.Equal(1, l.GetProperty("themes")[0].GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/v1/course/lessons?language=zz")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}")).StatusCode);
    }

    [Fact]
    public async Task La_prossima_scheda_porta_i_campi_e_si_scorre_fra_fatte_risposte_e_saltate()
    {
        await Load();
        var u = await LoadedCards();
        var (me, _) = await SignIn("me");
        var (other, _) = await SignIn("other");

        var first = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        Assert.False(first.GetProperty("finished").GetBoolean());
        Assert.Equal(5, first.GetProperty("remaining").GetInt32());
        Assert.Equal("word", first.GetProperty("card").GetProperty("kind").GetString());
        Assert.Empty(first.GetProperty("card").GetProperty("fields").EnumerateArray());
        Assert.Equal(u.Word, first.GetProperty("unit").GetProperty("id").GetGuid());

        await PostText(me, u.Word, "ciao-sdc");       // una parola che non cambia: la via di sempre, sull'unità dell'archivio
        var second = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        var card = second.GetProperty("card");
        Assert.Equal("noun", card.GetProperty("kind").GetString());
        Assert.Equal("Animali", card.GetProperty("theme").GetString());
        Assert.Equal(_lesson, card.GetProperty("lesson").GetInt32());
        Assert.Equal(["sg", "pl"], card.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString()));
        Assert.Equal("più di uno", card.GetProperty("fields")[1].GetProperty("hint").GetString());
        Assert.Equal(4, second.GetProperty("remaining").GetInt32());
        Assert.Equal(u.Noun, second.GetProperty("unit").GetProperty("id").GetGuid());

        // Le proposte di un altro portano le forme.
        await PostForms(other, u.Noun, new { sg = "su cane", pl = "sos canes" });
        var withOthers = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        var theirs = withOthers.GetProperty("proposals")[0];
        Assert.Equal("su cane · sos canes", theirs.GetProperty("text").GetString());
        Assert.Equal(["sg", "pl"], theirs.GetProperty("forms").EnumerateArray().Select(f => f.GetProperty("key").GetString()));
        Assert.Equal("sos canes", theirs.GetProperty("forms")[1].GetProperty("text").GetString());

        // Saltata, la scheda passa avanti; finite le altre torna.
        Assert.Equal(HttpStatusCode.NoContent, (await me.PostAsJsonAsync($"/v1/units/{u.Noun}/skip", new { language = "sdc" })).StatusCode);
        var third = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        Assert.Equal(u.Adjective, third.GetProperty("unit").GetProperty("id").GetGuid());
        foreach (var skipped in new[] { u.Adjective, u.Verb, u.Phrase }) await me.PostAsJsonAsync($"/v1/units/{skipped}/skip", new { language = "sdc" });
        var again = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        Assert.True(again.GetProperty("repeatedSkipped").GetBoolean());
        Assert.Equal(u.Noun, again.GetProperty("unit").GetProperty("id").GetGuid());     // la saltata meno di recente
        Assert.Equal(HttpStatusCode.NotFound, (await me.GetAsync("/v1/course/next?language=sdc&lesson=999999")).StatusCode);
    }

    [Fact]
    public async Task Il_verbo_della_lingua_e_la_scelta_altrimenti_la_prima_approvata_altrimenti_niente()
    {
        await Load();
        var u = await LoadedCards();
        var (me, _) = await SignIn("me");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        // Le prime tre schede: si rispondono per arrivare al verbo.
        await PostText(me, u.Word, "ciao");
        await PostForms(me, u.Noun, new { sg = "su cane" });
        await PostForms(me, u.Adjective, new { m_sg = "bonu" });
        var next = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        Assert.Equal("verb", next.GetProperty("card").GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, next.GetProperty("card").GetProperty("base").ValueKind);
        Assert.Empty(next.GetProperty("card").GetProperty("known").EnumerateArray());
        Assert.Equal("io mangio", next.GetProperty("card").GetProperty("fields")[0].GetProperty("label").GetString());
        Assert.Equal($"*mangio* qui.", next.GetProperty("card").GetProperty("fields")[0].GetProperty("example").GetString());

        var primo = await ApproveOk(cur, await PostText(author, u.ArchiveVerb, "pappare"));
        var secondo = await ApproveOk(cur, await PostText(author, u.ArchiveVerb, "mandigare"));
        next = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        Assert.Equal("pappare", next.GetProperty("card").GetProperty("base").GetString());        // la prima approvata
        Assert.Equal(["pappare", "mandigare"], next.GetProperty("card").GetProperty("known").EnumerateArray().Select(k => k.GetProperty("text").GetString()));
        Assert.Equal(HttpStatusCode.NoContent, (await Choose(cur, u.ArchiveVerb, secondo)).StatusCode);
        next = await J(await me.GetAsync($"/v1/course/next?language=sdc&lesson={_lesson}"));
        Assert.Equal("mandigare", next.GetProperty("card").GetProperty("base").GetString());      // la scelta vince
        Assert.NotEqual(primo, secondo);
    }

    // ---- rispondere a una scheda --------------------------------------------------------------

    [Fact]
    public async Task Le_caselle_vuote_si_ammettono_ma_una_deve_essere_piena_e_il_testo_e_il_riassunto()
    {
        await Load();
        var u = await LoadedCards();
        var (me, _) = await SignIn("me");
        var id = await PostForms(me, u.Noun, new { sg = "su cane", pl = "  " });
        await using (var db = _pg.NewDb())
        {
            Assert.Equal("su cane", (await db.Proposals.SingleAsync(p => p.Id == id)).Text);
            Assert.Equal(["sg"], await db.ProposalForms.Where(f => f.ProposalId == id).Select(f => f.Key).ToListAsync());
        }
        // Verbo: il verbo usato davanti, poi le forme nell'ordine dei campi (anche se arrivano in disordine).
        var verb = await PostForms(me, u.Verb, new Dictionary<string, string> { ["2s"] = "mandigas", ["inf"] = "mandigare", ["1s"] = "mandigo" });
        await using (var db = _pg.NewDb())
        {
            Assert.Equal("mandigare: mandigo · mandigas", (await db.Proposals.SingleAsync(p => p.Id == verb)).Text);
            Assert.Equal(3, await db.ProposalForms.CountAsync(f => f.ProposalId == verb));
        }
        // Tutte vuote.
        var empty = await me.PostAsJsonAsync($"/v1/course/cards/{u.Adjective}/proposals", new { language = "sdc", forms = new { m_sg = "", f_sg = " " } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);
        var body = await J(empty);
        Assert.Equal("invalid_forms", body.GetProperty("error").GetString());
        Assert.Equal("empty", body.GetProperty("errors").GetProperty("_")[0].GetString());
        // Un verbo senza il verbo usato.
        var noInf = await J(await me.PostAsJsonAsync($"/v1/course/cards/{u.Verb}/proposals", new { language = "sdc", forms = new Dictionary<string, string> { ["1s"] = "x" } }));
        Assert.Equal("invalid_forms", noInf.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Una_scheda_in_disaccordo_fra_paese_e_lingua_e_422_prima_dei_doppioni_e_non_scrive_niente()
    {
        await Load();
        var u = await LoadedCards();
        var (me, meId) = await SignIn("me");
        await PostForms(me, u.Noun, new { sg = "su cane" }, comune: "Sorso");
        // Già scritta nel database, la stessa scheda per Nuoro: la regola viene prima del doppione (422, non 409).
        await using (var seed = _pg.NewDb())
        {
            seed.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = u.Noun, LanguageCode = "sdc", Text = "su cane", AuthorId = meId, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow, Place = "Nuoro", IsVariant = true });
            await seed.SaveChangesAsync();
        }
        var res = await me.PostAsJsonAsync($"/v1/course/cards/{u.Noun}/proposals", new { language = "sdc", forms = new { sg = "su cane" }, comune = "Nuoro" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var j = await J(res);
        Assert.Equal("place_language_mismatch", j.GetProperty("error").GetString());
        Assert.Equal("Nuoro", j.GetProperty("place").GetString());
        Assert.Equal("nuorese", j.GetProperty("expected").GetString());
        await using var db = _pg.NewDb();
        Assert.Equal(2, await db.Proposals.CountAsync(p => p.UnitId == u.Noun));
        // Il paese facoltativo e uno d'accordo con la lingua (Sassari, sassarese) passano.
        await PostForms(me, u.Noun, new { sg = "su cane bellu" });
        await PostForms(me, u.Noun, new { sg = "su cane mannu" }, comune: "Sassari");
    }

    [Fact]
    public async Task Un_campo_non_valido_si_dice_per_campo_e_le_vie_sbagliate_sono_rifiutate()
    {
        await Load();
        var u = await LoadedCards();
        var (me, _) = await SignIn("me");
        var bad = await me.PostAsJsonAsync($"/v1/course/cards/{u.Noun}/proposals", new { language = "sdc", forms = new { sg = "su <cane>", pl = "sos canes", altro = "x" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        var errors = (await J(bad)).GetProperty("errors");
        Assert.Contains("forbidden_chars", errors.GetProperty("sg").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("unknown_field", errors.GetProperty("altro").EnumerateArray().Select(e => e.GetString()));
        Assert.False(errors.TryGetProperty("pl", out _));
        var tooLong = await me.PostAsJsonAsync($"/v1/course/cards/{u.Noun}/proposals", new { language = "sdc", forms = new { sg = new string('a', 81) } });
        Assert.Contains("too_long", (await J(tooLong)).GetProperty("errors").GetProperty("sg").EnumerateArray().Select(e => e.GetString()));
        var place = await me.PostAsJsonAsync($"/v1/course/cards/{u.Noun}/proposals", new { language = "sdc", forms = new { sg = "su cane" }, comune = "Nessun Posto" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, place.StatusCode);

        // Le schede con campi non passano dalla via del testo; quelle senza sì.
        var viaText = await me.PostAsJsonAsync($"/v1/units/{u.Noun}/proposals", new { language = "sdc", text = "su cane" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, viaText.StatusCode);
        Assert.Equal("use_course", (await J(viaText)).GetProperty("error").GetString());
        Assert.Equal("use_course", (await J(await me.PostAsJsonAsync($"/v1/units/{u.Verb}/proposals", new { language = "sdc", text = "mandigare" }))).GetProperty("error").GetString());
        var wordsViaCourse = await me.PostAsJsonAsync($"/v1/course/cards/{u.Word}/proposals", new { language = "sdc", forms = new { sg = "x" } });
        Assert.Equal("no_fields", (await J(wordsViaCourse)).GetProperty("error").GetString());
        await PostText(me, u.Phrase, "Frase di prova?");          // una frase: la via di sempre
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().PostAsJsonAsync($"/v1/course/cards/{u.Noun}/proposals", new { language = "sdc", forms = new { sg = "x" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await me.PostAsJsonAsync($"/v1/course/cards/{Guid.NewGuid()}/proposals", new { language = "sdc", forms = new { sg = "x" } })).StatusCode);

        await PostForms(me, u.Noun, new { sg = "su cane" });
        var again = await me.PostAsJsonAsync($"/v1/course/cards/{u.Noun}/proposals", new { language = "sdc", forms = new { sg = "SU CANE" } });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("already_proposed", (await J(again)).GetProperty("error").GetString());
    }

    // ---- fatta o no ----------------------------------------------------------------------------

    [Fact]
    public async Task Una_scheda_e_fatta_con_una_approvata_completa_o_senza_campi_con_una_approvata()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        Assert.Equal((0, 5), await Progress());

        // Parziale: approvata ma non completa.
        await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = "su cane" }));
        Assert.Equal((0, 5), await Progress());
        await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = "su cani", pl = "sos canes" }));
        Assert.Equal((1, 5), await Progress());
        // In un'altra lingua non conta.
        Assert.Equal((0, 5), await Progress("src"));
        // Verbo: tutte e sei le persone.
        await ApproveOk(cur, await PostForms(author, u.Verb, SixForms));
        Assert.Equal((2, 5), await Progress());
        // Una parola senza campi e una frase: basta una approvata.
        await ApproveOk(cur, await PostText(author, u.Word, "ciao"));
        await ApproveOk(cur, await PostText(author, u.Phrase, "Una frase."));
        Assert.Equal((4, 5), await Progress());
        // Pending e rifiutate non fanno una scheda fatta.
        var pending = await PostForms(author, u.Adjective, new { m_sg = "a", f_sg = "b", m_pl = "c", f_pl = "d" });
        Assert.Equal((4, 5), await Progress());
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{pending}/reject", new { reason = "no" })).StatusCode);
        Assert.Equal((4, 5), await Progress());
    }

    // ---- approvare e correggere una scheda -------------------------------------------------------

    [Fact]
    public async Task Approvare_con_le_forme_corrette_crea_una_proposta_nuova_con_le_sue_forme()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, curId) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var original = await PostForms(author, u.Noun, new { sg = "su cani", pl = "sos cani" });

        // Il testo non si usa per le schede con più forme; le forme invalide si dicono per campo.
        var text = await Approve(cur, original, text: "su cane");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, text.StatusCode);
        Assert.Equal("use_forms", (await J(text)).GetProperty("error").GetString());
        var invalid = await Approve(cur, original, new { sg = "su <cane>", pl = "sos canes" });
        Assert.Equal("invalid_forms", (await J(invalid)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Approve(cur, original, new { sg = "", pl = "" })).StatusCode);

        var corrected = await Approve(cur, original, new { sg = "su cane", pl = "sos canes" });
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        var body = await J(corrected);
        Assert.True(body.GetProperty("corrected").GetBoolean());
        var approvedId = body.GetProperty("approvedId").GetGuid();
        await using var db = _pg.NewDb();
        var approved = await db.Proposals.SingleAsync(p => p.Id == approvedId);
        Assert.Equal(("su cane · sos canes", ProposalStatus.Approved, original), (approved.Text, approved.Status, approved.OriginalProposalId));
        Assert.Equal(["sg:su cane", "pl:sos canes"], (await db.ProposalForms.Where(f => f.ProposalId == approvedId).ToListAsync()).OrderByDescending(f => f.Key).Select(f => $"{f.Key}:{f.Text}"));
        Assert.Equal(ProposalStatus.Superseded, (await db.Proposals.SingleAsync(p => p.Id == original)).Status);
        Assert.Equal(["sg:su cani", "pl:sos cani"], (await db.ProposalForms.Where(f => f.ProposalId == original).ToListAsync()).OrderByDescending(f => f.Key).Select(f => $"{f.Key}:{f.Text}"));
        Assert.Equal(curId, approved.CuratorId);
    }

    [Fact]
    public async Task Approvare_senza_cambiare_le_forme_o_con_le_stesse_non_e_una_correzione()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var a = await PostForms(author, u.Noun, new { sg = "su cane" });
        Assert.Equal(a, await ApproveOk(cur, a));
        var b = await PostForms(author, u.Verb, SixForms);
        Assert.Equal(b, await ApproveOk(cur, b, SixForms));
        await using var db = _pg.NewDb();
        Assert.Equal(ProposalStatus.Approved, (await db.Proposals.SingleAsync(p => p.Id == b)).Status);
        // Su una scheda senza campi le forme non si accettano.
        var word = await PostText(author, u.Word, "ciao");
        Assert.Equal("no_fields", (await J(await Approve(cur, word, new { sg = "x" }))).GetProperty("error").GetString());
    }

    [Fact]
    public async Task La_coda_la_storia_e_i_miei_contributi_portano_la_scheda_e_le_forme()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var id = await PostForms(author, u.Noun, new { sg = "su cane", pl = "sos canes" });

        var queue = await J(await cur.GetAsync($"/v1/review?language=sdc&project=corso&focus={id}"));
        Assert.Equal("noun", queue.GetProperty("card").GetProperty("kind").GetString());
        var prop = queue.GetProperty("proposals")[0];
        Assert.Equal("su cane · sos canes", prop.GetProperty("text").GetString());
        Assert.Equal(["sg", "pl"], prop.GetProperty("forms").EnumerateArray().Select(f => f.GetProperty("key").GetString()));
        Assert.Empty(prop.GetProperty("check").EnumerateArray());
        Assert.False(prop.GetProperty("muchLonger").GetBoolean());

        var approvedId = await ApproveOk(cur, id, new { sg = "su cane", pl = "sos cani" });
        var history = await J(await cur.GetAsync($"/v1/proposals/{approvedId}/history"));
        Assert.Equal("noun", history.GetProperty("card").GetProperty("kind").GetString());
        Assert.Equal("sos cani", history.GetProperty("approved")[0].GetProperty("forms")[1].GetProperty("text").GetString());
        Assert.Contains(history.GetProperty("events").EnumerateArray(), e => e.GetProperty("what").GetString() == "corrected");

        var mine = (await J(await author.GetAsync("/v1/me/proposals"))).EnumerateArray().Single();
        Assert.Equal("approved_corrected", mine.GetProperty("status").GetString());
        Assert.Equal("sos canes", mine.GetProperty("forms")[1].GetProperty("text").GetString());
        Assert.Equal("sos cani", mine.GetProperty("correctedForms")[1].GetProperty("text").GetString());
        Assert.Equal("noun", mine.GetProperty("card").GetProperty("kind").GetString());

        var list = await J(await cur.GetAsync("/v1/review/list?language=sdc&project=corso&status=approved"));
        var row = list.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == approvedId);
        Assert.Equal("noun", row.GetProperty("card").GetProperty("kind").GetString());
        Assert.Equal(2, row.GetProperty("forms").GetArrayLength());
    }

    [Fact]
    public async Task Annullare_riporta_la_scheda_in_attesa_e_annullare_una_correzione_ritira_la_nuova()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var plain = await PostForms(author, u.Noun, new { sg = "su cane" });
        await ApproveOk(cur, plain);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{plain}/undo", null)).StatusCode);
        await using var db = _pg.NewDb();
        Assert.Equal(ProposalStatus.Pending, (await db.Proposals.SingleAsync(p => p.Id == plain)).Status);

        var fixedUp = await ApproveOk(cur, plain, new { sg = "su cane", pl = "sos canes" });
        Assert.NotEqual(plain, fixedUp);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{fixedUp}/undo", null)).StatusCode);
        await using var check = _pg.NewDb();
        Assert.Equal(ProposalStatus.Withdrawn, (await check.Proposals.SingleAsync(p => p.Id == fixedUp)).Status);
        Assert.Equal(ProposalStatus.Pending, (await check.Proposals.SingleAsync(p => p.Id == plain)).Status);
    }

    [Fact]
    public async Task Una_scheda_con_campi_non_si_sposta_su_un_altro_significato()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var id = await PostForms(author, u.Noun, new { sg = "su cane" });
        var res = await cur.PostAsJsonAsync($"/v1/proposals/{id}/move", new { unitId = u.Noun });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }

    // ---- la forma del corso -------------------------------------------------------------------

    [Fact]
    public async Task Il_curatore_sceglie_la_forma_e_la_revisione_la_mostra_in_ordine_con_il_da_scegliere()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, curId) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var table = await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = "su cane", pl = "sos canes" }));
        var word = await ApproveOk(cur, await PostText(author, u.ArchiveNoun, "cane"));
        await ApproveOk(cur, await PostText(author, u.ArchiveNoun, "cani-arc"));

        var review = await J(await cur.GetAsync($"/v1/review/course?language=sdc&lesson={_lesson}"));
        var cards = review.GetProperty("cards").EnumerateArray().ToList();
        Assert.Equal(["word", "noun", "adjective", "verb", "phrase"], cards.Select(c => c.GetProperty("card").GetProperty("kind").GetString()));
        var noun = cards[1];
        Assert.True(noun.GetProperty("toChoose").GetBoolean());
        Assert.Equal(["word", "word", "card"], noun.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("level").GetString()));
        Assert.Equal("su cane · sos canes", noun.GetProperty("options").EnumerateArray().Single(o => o.GetProperty("level").GetString() == "card").GetProperty("text").GetString());
        Assert.All(noun.GetProperty("options").EnumerateArray(), o => Assert.False(o.GetProperty("chosen").GetBoolean()));
        Assert.False(cards[2].GetProperty("toChoose").GetBoolean());          // nessuna forma approvata: niente da scegliere

        Assert.Equal(HttpStatusCode.NoContent, (await Choose(cur, u.Noun, table)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Choose(cur, u.ArchiveNoun, word)).StatusCode);
        Assert.Equal(table, await ChoiceOf(u.Noun));
        Assert.Equal(word, await ChoiceOf(u.ArchiveNoun));
        review = await J(await cur.GetAsync($"/v1/review/course?language=sdc&lesson={_lesson}"));
        noun = review.GetProperty("cards")[1];
        Assert.False(noun.GetProperty("toChoose").GetBoolean());
        Assert.Equal([word, table], noun.GetProperty("options").EnumerateArray().Where(o => o.GetProperty("chosen").GetBoolean()).Select(o => o.GetProperty("proposalId").GetGuid()).OrderBy(x => x == table ? 1 : 0));
        // Si cambia scelta e si toglie; il registro dello staff le segna.
        Assert.Equal(HttpStatusCode.NoContent, (await Choose(cur, u.Noun, null)).StatusCode);
        Assert.Null(await ChoiceOf(u.Noun));
        await using var db = _pg.NewDb();
        var log = await db.StaffActions.Where(a => a.ActorId == curId && a.Kind == "course_form_chosen").ToListAsync();
        Assert.Equal(3, log.Count);
        Assert.Contains(log, a => a.ProposalId == table && a.Detail!.Contains("su cane · sos canes"));
    }

    [Fact]
    public async Task Chi_non_e_curatore_della_lingua_non_vede_ne_sceglie_e_la_scelta_vale_solo_su_forme_approvate()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (other, _) = await SignIn("oth", curator: ["src"]);
        var (author, _) = await SignIn("aut");
        var pending = await PostForms(author, u.Noun, new { sg = "su cane" });
        var approved = await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = "un altro cane" }));

        foreach (var c in new[] { author, other, NewClient() })
        {
            var read = await c.GetAsync($"/v1/review/course?language=sdc&lesson={_lesson}");
            Assert.Contains(read.StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized });
            Assert.Contains((await Choose(c, u.Noun, approved)).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized });
        }
        Assert.Null(await ChoiceOf(u.Noun));
        Assert.Equal(HttpStatusCode.Conflict, (await Choose(cur, u.Noun, pending)).StatusCode);                    // in attesa: non vale
        Assert.Equal(HttpStatusCode.Conflict, (await Choose(cur, u.Verb, approved)).StatusCode);                   // di un'altra unità
        Assert.Equal(HttpStatusCode.Forbidden, (await Choose(cur, u.Noun, approved, "src")).StatusCode);           // un'altra lingua: non è la sua
        Assert.Equal(HttpStatusCode.NotFound, (await Choose(cur, Guid.NewGuid(), approved)).StatusCode);           // non è una scheda
        Assert.Null(await ChoiceOf(u.Noun));
    }

    [Fact]
    public async Task La_scelta_segue_la_forma_corretta()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var table = await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = "su cane", pl = "sos canes" }));
        var word = await ApproveOk(cur, await PostText(author, u.ArchiveNoun, "cane"));
        await Choose(cur, u.Noun, table);
        await Choose(cur, u.ArchiveNoun, word);

        var tableRes = await cur.PostAsJsonAsync($"/v1/proposals/{table}/correct", new { forms = new { sg = "su cane", pl = "sos cani" } });
        Assert.Equal(HttpStatusCode.OK, tableRes.StatusCode);
        var newTable = (await J(tableRes)).GetProperty("approvedId").GetGuid();
        var wordRes = await cur.PostAsJsonAsync($"/v1/proposals/{word}/correct", new { text = "cani" });
        Assert.Equal(HttpStatusCode.OK, wordRes.StatusCode);
        var newWord = (await J(wordRes)).GetProperty("approvedId").GetGuid();
        Assert.Equal(newTable, await ChoiceOf(u.Noun));
        Assert.Equal(newWord, await ChoiceOf(u.ArchiveNoun));
        await using var db = _pg.NewDb();
        Assert.Equal("su cane · sos cani", (await db.Proposals.SingleAsync(p => p.Id == newTable)).Text);
        Assert.Equal(2, await db.ProposalForms.CountAsync(f => f.ProposalId == newTable));
        // Le stesse forme non sono una correzione; il testo non si usa sulle schede con forme.
        Assert.Equal(HttpStatusCode.Conflict, (await cur.PostAsJsonAsync($"/v1/proposals/{newTable}/correct", new { forms = new { sg = "su cane", pl = "sos cani" } })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cur.PostAsJsonAsync($"/v1/proposals/{newTable}/correct", new { text = "x" })).StatusCode);
    }

    [Fact]
    public async Task La_scelta_sparisce_quando_la_forma_non_e_piu_approvata_togli_annulla_sposta()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");

        // Tolta.
        var table = await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = "su cane", pl = "sos canes" }));
        await Choose(cur, u.Noun, table);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{table}/remove", new { reason = "Prova" })).StatusCode);
        Assert.Null(await ChoiceOf(u.Noun));

        // Annullata (subito dopo l'approvazione).
        var verb = await ApproveOk(cur, await PostForms(author, u.Verb, SixForms));
        await Choose(cur, u.Verb, verb);
        Assert.Equal(verb, await ChoiceOf(u.Verb));
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{verb}/undo", null)).StatusCode);
        Assert.Null(await ChoiceOf(u.Verb));

        // Spostata: la parola dell'archivio ha un altro significato con lo stesso testo.
        Guid other;
        await using (var db = _pg.NewDb())
        {
            var word = await db.Units.SingleAsync(x => x.Id == u.ArchiveNoun);
            other = Guid.NewGuid();
            db.Units.Add(new Unit { Id = other, ProjectId = word.ProjectId, Text = word.Text, Context = "aggettivo", Section = "Aggettivi" });
            await db.SaveChangesAsync();
        }
        var form = await ApproveOk(cur, await PostText(author, u.ArchiveNoun, "cane"));
        await Choose(cur, u.ArchiveNoun, form);
        Assert.Equal(form, await ChoiceOf(u.ArchiveNoun));
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{form}/move", new { unitId = other })).StatusCode);
        Assert.Null(await ChoiceOf(u.ArchiveNoun));
    }

    [Fact]
    public async Task Una_forma_esclusa_dalla_pubblicazione_non_e_piu_la_forma_del_corso()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var proposal = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            db.Proposals.Add(new Proposal
            {
                Id = proposal, UnitId = u.ArchiveNoun, LanguageCode = "sdc", Text = "cane", Origin = ProposalOrigin.Import, Status = ProposalStatus.Approved,
                CreatedAt = DateTimeOffset.UtcNow, DecidedAt = DateTimeOffset.UtcNow, IsVariant = true, Source = "volume", License = FormLicenses.Reserved,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.NoContent, (await Choose(cur, u.ArchiveNoun, proposal)).StatusCode);
        await using (var db = _pg.NewDb()) Assert.True(await ReservedForms.ExcludeAsync(db) >= 1);
        Assert.Null(await ChoiceOf(u.ArchiveNoun));
    }

    [Fact]
    public async Task Cancellare_l_account_ritira_le_schede_in_attesa_e_non_tocca_la_scelta_di_una_forma_approvata()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var approved = await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = "su cane", pl = "sos canes" }));
        await Choose(cur, u.Noun, approved);
        var pending = await PostForms(author, u.Verb, SixForms);
        Assert.Equal(HttpStatusCode.NoContent, (await author.DeleteAsync("/v1/me")).StatusCode);
        await using var db = _pg.NewDb();
        Assert.Equal(ProposalStatus.Withdrawn, (await db.Proposals.SingleAsync(p => p.Id == pending)).Status);
        Assert.Equal(6 + 1, await db.ProposalForms.CountAsync(f => f.ProposalId == pending));       // le forme restano nella storia
        Assert.Equal(approved, await ChoiceOf(u.Noun));                                           // l'approvata resta, e con lei la scelta
    }

    // ---- la pagina della parola -----------------------------------------------------------------

    [Fact]
    public async Task La_parola_mostra_la_tabella_completa_la_scelta_vince_e_le_incomplete_non_ci_sono()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc", "src"]);
        var (author, _) = await SignIn("aut");

        var anon = NewClient();
        async Task<JsonElement> Word() => (await J(await anon.GetAsync($"/v1/word?it={Verbo}"))).GetProperty("results")[0];
        Assert.Empty((await Word()).GetProperty("tenses").EnumerateArray());

        var first = await ApproveOk(cur, await PostForms(author, u.Verb, SixForms));
        var second = await ApproveOk(cur, await PostForms(author, u.Verb, new Dictionary<string, string> { ["inf"] = "pappare", ["1s"] = "pappo", ["2s"] = "pappas", ["3s"] = "pappat", ["1p"] = "pappamus", ["2p"] = "pappades", ["3p"] = "pappant" }));
        // Una proposta approvata a metà, in un'altra lingua, non compare.
        await ApproveOk(cur, await PostForms(author, u.Verb, new Dictionary<string, string> { ["inf"] = "pappai", ["1s"] = "pappu" }, "src"));

        var word = await Word();
        var tenses = word.GetProperty("tenses").EnumerateArray().ToList();
        Assert.Single(tenses);                                                            // una tabella per lingua
        var t = tenses[0];
        Assert.Equal(("presente", "sdc", "Sassarese", "mandigare"), (t.GetProperty("tense").GetString(), t.GetProperty("language").GetString(), t.GetProperty("languageName").GetString(), t.GetProperty("infinitive").GetString()));
        Assert.Equal(["io", "tu", "lui, lei", "noi", "voi", "loro"], t.GetProperty("forms").EnumerateArray().Select(f => f.GetProperty("label").GetString()));
        Assert.Equal(["mandigo", "mandigas", "mandigat", "mandigamus", "mandigades", "mandigant"], t.GetProperty("forms").EnumerateArray().Select(f => f.GetProperty("text").GetString()));
        Assert.Equal("1s", t.GetProperty("forms")[0].GetProperty("key").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await Choose(cur, u.Verb, second)).StatusCode);
        t = (await Word()).GetProperty("tenses")[0];
        Assert.Equal("pappare", t.GetProperty("infinitive").GetString());                  // la scelta
        Assert.Equal("pappo", t.GetProperty("forms")[0].GetProperty("text").GetString());
        Assert.NotEqual(first, second);
        // Un nome non ha tabelle.
        Assert.Empty((await J(await anon.GetAsync($"/v1/word?it={Cane}"))).GetProperty("results")[0].GetProperty("tenses").EnumerateArray());
    }

    // ---- le schede non escono in pubblico -----------------------------------------------------------

    [Fact]
    public async Task Il_progetto_corso_non_compare_in_nessuna_superficie_pubblica_ne_nei_conteggi()
    {
        await Load();
        var u = await LoadedCards();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut", nickname: "Corsista-" + _tag);
        var forma = _tag + "zzforma";
        await ApproveOk(cur, await PostForms(author, u.Noun, new { sg = forma }));
        await ApproveOk(cur, await PostText(author, u.Phrase, $"Traduzione {_tag}zzfrase."));
        await ApproveOk(cur, await PostForms(author, u.Verb, SixForms));
        var anon = NewClient();

        // Né le forme né le frasi delle schede.
        foreach (var url in new[] { $"/v1/search?q={forma}", $"/v1/search?q={_tag}zzfrase", $"/v1/search?q={Frase.Replace(" ", "+")}" })
            Assert.Equal(0, (await J(await anon.GetAsync(url))).GetProperty("total").GetInt32());
        foreach (var url in new[] { "/v1/archive", "/v1/home", "/v1/phrases", $"/v1/word?it={Cane}", "/v1/projects/archivio/progress" })
        {
            var raw = await (await anon.GetAsync(url)).Content.ReadAsStringAsync();
            Assert.DoesNotContain(forma, raw);
            Assert.DoesNotContain(_tag + "zzfrase", raw);
            Assert.DoesNotContain("Corsista-" + _tag, raw);          // chi ha scritto nelle schede non va in classifica né nei ringraziamenti
            Assert.DoesNotContain(Frase, raw);
        }
        // La parola dell'archivio resta com'è: la pagina pubblica ha solo la sua unità.
        var word = await J(await anon.GetAsync($"/v1/word?it={Cane}"));
        Assert.Single(word.GetProperty("results").EnumerateArray());
        Assert.Equal(u.ArchiveNoun, word.GetProperty("results")[0].GetProperty("unitId").GetGuid());
        // Un testo che esiste solo come frase del corso non è una parola.
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/v1/word?it={Uri.EscapeDataString(Frase)}")).StatusCode);
        // Il progetto non si sfoglia come gli altri: né l'avanzamento, né la prossima, né il catalogo.
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/v1/projects/corso/progress")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await author.GetAsync("/v1/projects/corso/next?language=sdc")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/v1/catalogs/corso/sdc/latest")).StatusCode);
        // Ai conteggi dell'archivio non si aggiunge niente.
        await using var db = _pg.NewDb();
        var archive = await db.Projects.SingleAsync(p => p.Slug == "archivio");
        var progress = (await J(await anon.GetAsync("/v1/projects/archivio/progress"))).GetProperty("languages").EnumerateArray().Single(l => l.GetProperty("code").GetString() == "sdc");
        Assert.Equal(await db.Units.CountAsync(x => x.ProjectId == archive.Id && x.Active && x.Core), progress.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Le_parole_aggiunte_dal_corso_non_contano_in_N_di_3000_ne_nelle_sezioni()
    {
        await Load();
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (author, _) = await SignIn("aut");
        var anon = NewClient();
        async Task<(int, int, int, int)> Count()
        {
            var l = (await J(await anon.GetAsync("/v1/projects/archivio/progress"))).GetProperty("languages").EnumerateArray().Single(x => x.GetProperty("code").GetString() == "sdc");
            var sections = l.GetProperty("sections").EnumerateArray().ToList();
            return (l.GetProperty("total").GetInt32(), l.GetProperty("approved").GetInt32(),
                sections.Sum(x => x.GetProperty("total").GetInt32()), sections.Sum(x => x.GetProperty("approved").GetInt32()));
        }
        var before = await Count();
        // Una parola della lezione che non cambia (priorità 0) e a cui si risponde: non sposta nessun numero.
        var u = await LoadedCards();
        await ApproveOk(cur, await PostText(author, u.Word, _tag + "ciaoxx"));
        Assert.Equal(before, await Count());
        await using var db = _pg.NewDb();
        var word = await db.Units.SingleAsync(x => x.Id == u.Word);
        Assert.Equal(0, word.Priority);
        Assert.False(word.Core);
    }

    [Fact]
    public async Task Parole_e_corso_ripetuti_in_qualunque_ordine_non_cambiano_niente_e_non_duplicano_porta_latte_olio_uno()
    {
        var lemmi = Path.Combine(TrovaArchivio(), "lemmi-10000.tsv");
        await File.WriteAllTextAsync(Path.Combine(_dir, "parole.tsv"),
            "tema\tparola\tcategoria\tforme_da_chiedere\nCasa\tporta\tnome f\t\nCibo\tlatte\tnome m\t\nCibo\tolio\tnome m\t\nNumeri\tuno\tpronome\t\n");
        await File.WriteAllTextAsync(Path.Combine(_dir, "verbi.tsv"), "verbo\tpersona\tpresente\tesempio\n");
        await File.WriteAllTextAsync(Path.Combine(_dir, "frasi.tsv"), "n\tfrase\tsituazione\n");

        async Task Parole() { await using var db = _pg.NewDb(); await new WordLoader(db, new SourceImporter(db, TimeProvider.System)).LoadAsync(lemmi); }
        async Task Corso() { await using var db = _pg.NewDb(); await new CourseLoader(db).LoadAsync(_dir); }
        async Task<string> Stato()
        {
            await using var db = _pg.NewDb();
            var righe = await db.Units.AsNoTracking().Where(u => u.ProjectId == new Guid("00000000-0000-0000-0000-00000000a002") && u.Active)
                .OrderBy(u => u.Text).ThenBy(u => u.Context).Select(u => $"{u.Text}|{u.Context}|{u.Section}|{u.Priority}|{u.Core}").ToListAsync();
            return $"{righe.Count}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', righe))))}";
        }

        await Parole(); await Corso();
        var primo = await Stato();
        await Parole(); await Corso();
        Assert.Equal(primo, await Stato());                       // la seconda volta non cambia niente
        await Corso(); await Parole();
        Assert.Equal(primo, await Stato());                       // e l'ordine non conta

        await using var db = _pg.NewDb();
        var quattro = await db.Units.AsNoTracking().Where(u => u.ProjectId == new Guid("00000000-0000-0000-0000-00000000a002") && u.Active
            && ((u.Text == "porta" && u.Context == "nome f") || (u.Text == "latte" && u.Context == "nome m") || (u.Text == "olio" && u.Context == "nome m") || (u.Text == "uno" && u.Context == "pronome"))).ToListAsync();
        Assert.Equal(4, quattro.Count);                           // una riga sola ciascuna: nessun duplicato
        Assert.All(quattro, u => Assert.True(u.Core));            // sono nel nucleo, non parole aggiunte dal corso
        Assert.Equal(4, await db.Units.CountAsync(u => u.ProjectId == new Guid("00000000-0000-0000-0000-00000000a002") && u.Active && (u.Text == "porta" || u.Text == "latte" || u.Text == "olio" || u.Text == "uno")));
        await db.Units.Where(u => u.ProjectId == new Guid("00000000-0000-0000-0000-00000000a002") && u.Active)   // il database è condiviso
            .ExecuteUpdateAsync(x => x.SetProperty(u => u.Active, false).SetProperty(u => u.Core, false));
    }

    private static string TrovaArchivio()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "data", "archivio", "lemmi-10000.tsv"))) return Path.Combine(d.FullName, "data", "archivio");
        throw new FileNotFoundException("lemmi-10000.tsv");
    }
}
