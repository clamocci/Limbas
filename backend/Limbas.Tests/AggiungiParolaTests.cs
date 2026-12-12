// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Domain;
using Limbas.Application;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;

namespace Limbas.Tests;

/// <summary>
/// «Aggiungi una parola»: i tre casi, e la regola che una parola non approvata non esce da nessuna rotta pubblica (cache compresa).
/// Le parole e le forme inventate sono segnate [ESEMPIO] o hanno un prefisso: nessuna è sarda vera.
/// </summary>
[Collection("pg")]
public class AggiungiParolaTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _run = "zz" + Guid.NewGuid().ToString("N")[..8];
    private static readonly Guid ArchiveId = new("00000000-0000-0000-0000-00000000a002");

    public AggiungiParolaTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
                ["Public:CacheSeconds"] = "60",      // la cache c'è davvero: le parole non approvate non devono starci
            }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        using var db = pg.NewDb();
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending).ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
        db.Curators.ExecuteDelete();
    }

    public void Dispose()
    {
        _factory.Dispose();
        using var db = _pg.NewDb();
        // Le parole di questa prova si spengono: non restano in giro per le altre.
        db.Units.Where(u => u.AddedByPeople && u.Text.StartsWith(_run)).ExecuteUpdate(x => x.SetProperty(u => u.Active, false));
    }

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(HttpClient Client, Guid UserId)> SignIn(string tag, bool curator = false)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        if (curator) db.Curators.Add(new Curator { UserId = id, LanguageCode = "sdc" });
        await db.SaveChangesAsync();
        return (c, id);
    }

    private static Task<HttpResponseMessage> Add(HttpClient c, Dictionary<string, string> fields) =>
        c.PostAsync("/v1/words", new MultipartFormDataContent().With(fields));

    private static Dictionary<string, string> Italian(string form, string italian, string category = "nome", string? meaning = null, string? unitId = null)
    {
        var f = new Dictionary<string, string> { ["language"] = "sdc", ["text"] = form, ["italian"] = italian, ["category"] = category };
        if (meaning is not null) f["meaning"] = meaning;
        if (unitId is not null) f["unitId"] = unitId;
        return f;
    }

    private static Dictionary<string, string> Local(string form, string meaning, string category = "nome", string language = "sdc") =>
        new() { ["language"] = language, ["text"] = form, ["none"] = "true", ["category"] = category, ["meaning"] = meaning };

    private static async Task<Guid> Created(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return Guid.Parse((await J(r)).GetProperty("id").GetString()!);
    }

    private async Task<Unit> UnitOf(Guid proposal)
    {
        await using var db = _pg.NewDb();
        var unitId = await db.Proposals.Where(p => p.Id == proposal).Select(p => p.UnitId).SingleAsync();
        return await db.Units.AsNoTracking().SingleAsync(u => u.Id == unitId);
    }

    private async Task<Guid> ActiveArchiveUnit(string text, string context = "nome")
    {
        await using var db = _pg.NewDb();
        var u = new Unit { Id = Guid.NewGuid(), ProjectId = ArchiveId, Text = text, Context = context, Section = "Nomi", Priority = 1, Active = true };
        db.Units.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private static Task<HttpResponseMessage> Approve(HttpClient c, Guid id, object? body = null) => c.PostAsJsonAsync($"/v1/proposals/{id}/approve", body ?? new { });

    /// <summary>Tutte le rotte pubbliche che potrebbero mostrare la parola: dicono se compare, in qualunque forma.</summary>
    private async Task<List<string>> WhereVisible(string needle)
    {
        var anon = NewClient();
        var seen = new List<string>();
        async Task Check(string name, string url)
        {
            var res = await anon.GetAsync(url);
            if (res.StatusCode == HttpStatusCode.OK && (await res.Content.ReadAsStringAsync()).Contains(needle, StringComparison.OrdinalIgnoreCase)) seen.Add(name);
        }
        await Check("search", $"/v1/search?q={Uri.EscapeDataString(needle)}");
        await Check("word", $"/v1/word?it={Uri.EscapeDataString(needle)}");
        await Check("local", $"/v1/word?local={Uri.EscapeDataString(needle)}");
        await Check("archive", "/v1/archive");
        await Check("suggest", $"/v1/words/suggest?q={Uri.EscapeDataString(needle[..Math.Min(needle.Length, 6)])}");
        await Check("home", "/v1/home");
        await Check("phrases", "/v1/phrases");
        return seen;
    }

    // ---- parola italiana nuova ------------------------------------------------------------

    [Fact]
    public async Task Una_parola_italiana_nuova_nasce_spenta_e_non_esce_da_nessuna_rotta_pubblica()
    {
        var (a, _) = await SignIn("a");
        var word = _run + "asfodelo";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + word, word, meaning: "Un fiore.")));

        var unit = await UnitOf(id);
        Assert.True(unit.AddedByPeople);
        Assert.False(unit.Active);
        Assert.False(unit.Core);
        Assert.Equal(ArchiveId, unit.ProjectId);
        Assert.Equal("nome", unit.Context);
        await using (var db = _pg.NewDb()) Assert.Equal("Un fiore.", (await db.WordDetails.SingleAsync(d => d.ProposalId == id)).Meaning);

        // Prima la cache viene riempita, poi si guarda: la parola in attesa non c'è da nessuna parte.
        _ = await NewClient().GetAsync("/v1/archive");
        _ = await NewClient().GetAsync($"/v1/search?q={word}");
        Assert.Empty(await WhereVisible(word));
        Assert.Empty(await WhereVisible("[ESEMPIO] " + word));
    }

    [Fact]
    public async Task Approvare_la_accende_e_annullare_la_rispegne_anche_con_la_cache()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var word = _run + "iscraria";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + word + "x", word)));

        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        Assert.True((await UnitOf(id)).Active);
        var visible = await WhereVisible(word);
        Assert.Contains("search", visible);
        Assert.Contains("word", visible);
        Assert.Contains("archive", visible);

        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{id}/undo", null)).StatusCode);
        Assert.False((await UnitOf(id)).Active);
        Assert.Empty(await WhereVisible(word));      // né dal database né dalla cache
    }

    [Fact]
    public async Task Rifiutare_non_la_rende_mai_visibile_e_togliere_o_correggere_lasciano_la_regola()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var word = _run + "rifiutata";
        var no = await Created(await Add(a, Italian("[ESEMPIO] " + word + "x", word)));
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{no}/reject", new { reason = "Non è questa." })).StatusCode);
        Assert.False((await UnitOf(no)).Active);
        Assert.Empty(await WhereVisible(word));

        var ok = _run + "tolta";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + ok + "x", ok)));
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        Assert.True((await UnitOf(id)).Active);

        // «Correggi» dopo l'approvazione: la forma nuova sostituisce la vecchia e la parola resta accesa.
        var res = await cur.PostAsJsonAsync($"/v1/proposals/{id}/correct", new { text = "[ESEMPIO] " + ok + "y" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var corrected = Guid.Parse((await J(res)).GetProperty("approvedId").GetString()!);
        Assert.True((await UnitOf(corrected)).Active);
        Assert.Contains("word", await WhereVisible(ok));

        // «Togli» l'ultima forma: la parola si rispegne.
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{corrected}/remove", new { reason = "Prova." })).StatusCode);
        Assert.False((await UnitOf(corrected)).Active);
        Assert.Empty(await WhereVisible(ok));
    }

    [Fact]
    public async Task Ritirare_la_proposta_in_attesa_lascia_la_parola_spenta()
    {
        var (a, _) = await SignIn("a");
        var word = _run + "ritirata";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + word + "x", word)));
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/v1/proposals/{id}/withdraw", null)).StatusCode);
        Assert.False((await UnitOf(id)).Active);
        Assert.Empty(await WhereVisible(word));
    }

    [Fact]
    public async Task Una_parola_italiana_che_c_e_gia_riceve_la_forma_e_con_piu_significati_serve_quello_scelto()
    {
        var (a, _) = await SignIn("a");
        var one = _run + "pane";
        var unit = await ActiveArchiveUnit(one);
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + one + "x", one)));      // la categoria non serve: la parola c'è
        await using (var db = _pg.NewDb())
        {
            Assert.Equal(unit, (await db.Proposals.SingleAsync(p => p.Id == id)).UnitId);
            Assert.False((await db.Units.SingleAsync(u => u.Id == unit)).AddedByPeople);
            Assert.Equal(1, await db.Units.CountAsync(u => u.ProjectId == ArchiveId && u.Text == one));
        }

        var many = _run + "questo";
        var u1 = await ActiveArchiveUnit(many, "pronome");
        var u2 = await ActiveArchiveUnit(many, "determinante");
        var ask = await Add(a, Italian("[ESEMPIO] " + many + "x", many));
        Assert.Equal(HttpStatusCode.Conflict, ask.StatusCode);
        var body = await J(ask);
        Assert.Equal("meaning_required", body.GetProperty("error").GetString());
        Assert.Equal(2, body.GetProperty("meanings").GetArrayLength());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, Italian("[ESEMPIO] " + many + "x", many, unitId: Guid.NewGuid().ToString()))).StatusCode);
        var chosen = await Created(await Add(a, Italian("[ESEMPIO] " + many + "x", many, unitId: u2.ToString())));
        await using var db2 = _pg.NewDb();
        Assert.Equal(u2, (await db2.Proposals.SingleAsync(p => p.Id == chosen)).UnitId);
        Assert.NotEqual(u1, u2);
    }

    [Fact]
    public async Task Una_parola_uguale_in_attesa_riceve_la_proposta_senza_doppioni()
    {
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var word = _run + "attesa";
        var p1 = await Created(await Add(a, Italian("[ESEMPIO] " + word + "a", word)));
        var p2 = await Created(await Add(b, Italian("[ESEMPIO] " + word + "b", word, category: "verbo")));      // la categoria sbagliata non crea un'altra parola: c'è una sola in attesa? no, la categoria dice che è un altro significato
        await using var db = _pg.NewDb();
        var units = await db.Units.Where(u => u.ProjectId == ArchiveId && u.Text == word).ToListAsync();
        // con la categoria diversa nasce un secondo significato in attesa; con la stessa categoria o senza, no
        Assert.Equal(2, units.Count);
        Assert.All(units, u => Assert.False(u.Active));
        var p3 = await Created(await Add(b, Italian("[ESEMPIO] " + word + "c", word)));      // senza categoria: la parola in attesa che c'è
        Assert.Contains((await db.Proposals.SingleAsync(p => p.Id == p3)).UnitId, units.Select(u => u.Id));
        Assert.NotEqual(p1, p2);
    }

    [Fact]
    public async Task Invii_insieme_della_stessa_parola_nuova_non_fanno_doppioni_ne_errori()
    {
        var users = new List<HttpClient>();
        for (var i = 0; i < 6; i++) users.Add((await SignIn("p" + i)).Client);
        var word = _run + "parallela";
        // sei persone, e due di queste mandano due volte la stessa forma
        var calls = users.Select((c, i) => Add(c, Italian("[ESEMPIO] " + word + i, word))).ToList();
        calls.Add(Add(users[0], Italian("[ESEMPIO] " + word + "0", word)));
        calls.Add(Add(users[1], Italian("[ESEMPIO] " + word + "1", word)));
        var results = await Task.WhenAll(calls);
        Assert.All(results, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict, $"{(int)r.StatusCode}"));
        Assert.Equal(6, results.Count(r => r.StatusCode == HttpStatusCode.Created));

        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.Units.CountAsync(u => u.ProjectId == ArchiveId && u.Text == word));
        var unit = await db.Units.SingleAsync(u => u.ProjectId == ArchiveId && u.Text == word);
        Assert.Equal(6, await db.Proposals.CountAsync(p => p.UnitId == unit.Id));
    }

    [Fact]
    public async Task Invii_insieme_di_una_parola_senza_italiano_non_fanno_doppioni()
    {
        var users = new List<HttpClient>();
        for (var i = 0; i < 5; i++) users.Add((await SignIn("q" + i)).Client);
        var word = _run + "paralocale";
        var results = await Task.WhenAll(users.Select(c => Add(c, Local(word, "Una cosa [ESEMPIO]."))));
        // La stessa forma già in attesa si rifiuta come per ogni proposta uguale (409): una sola passa, nessun errore del server, una sola unità.
        Assert.All(results, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict, $"{(int)r.StatusCode}"));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.Units.CountAsync(u => u.ProjectId == WordProjects.LocalId && u.Text == word));
        Assert.Equal(1, await db.Proposals.CountAsync(p => db.Units.Any(u => u.Id == p.UnitId && u.Text == word)));
    }

    [Fact]
    public async Task Le_regole_del_modulo_categoria_significato_lingua_e_login()
    {
        var (a, _) = await SignIn("a");
        var word = _run + "regole";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Add(NewClient(), Italian("x", word))).StatusCode);
        // parola italiana nuova: serve dire che parola è
        var f = Italian("[ESEMPIO] forma", word); f.Remove("category");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, f)).StatusCode);
        f["category"] = "cosa";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, f)).StatusCode);
        // senza una parola italiana uguale: il significato è obbligatorio
        var l = Local("[ESEMPIO] " + word, " ");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, l)).StatusCode);
        l["meaning"] = new string('x', 501);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, l)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, Italian("a<b", word))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, new Dictionary<string, string> { ["language"] = "sdc", ["text"] = "x", ["comune"] = "Qui non c'è" , ["italian"] = word, ["category"] = "nome" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Add(a, new Dictionary<string, string> { ["language"] = "xx", ["text"] = "x", ["italian"] = word, ["category"] = "nome" })).StatusCode);
        // la voce senza il paese non passa
        var voice = new MultipartFormDataContent().With(Italian("[ESEMPIO] " + word + "v", word));
        voice.Add(new ByteArrayContent([1, 2, 3]), "audio", "v.webm");
        foreach (var (k, v) in new Dictionary<string, string> { ["speaker"] = "self", ["adult"] = "true", ["consentVersion"] = "voce-2026-12-07-bozza" }) voice.Add(new StringContent(v), k);
        var res = await a.PostAsync("/v1/words", voice);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Contains("comune_required", (await J(res)).GetProperty("errors")[0].GetString());
        // nessuna unità è rimasta in giro per i tentativi falliti
        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.Units.CountAsync(u => u.Text.StartsWith(_run + "regole")));
    }

    // ---- parola senza una parola italiana uguale (progetto «locali») -----------------------

    [Fact]
    public async Task Una_parola_locale_ha_il_suo_progetto_e_si_trova_per_forma_e_per_significato_solo_dopo_l_approvazione()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var form = _run + "corbula";
        var meaning = "Cesto largo per il " + _run + "grano.";
        var id = await Created(await Add(a, Local(form, meaning)));

        var unit = await UnitOf(id);
        Assert.Equal(WordProjects.LocalId, unit.ProjectId);
        Assert.Equal(form, unit.Text);
        Assert.True(unit.AddedByPeople);
        Assert.False(unit.Active);
        Assert.Empty(await WhereVisible(form));
        Assert.Empty(await WhereVisible(_run + "grano"));

        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        var anon = NewClient();
        var byForm = await J(await anon.GetAsync($"/v1/search?q={form}"));
        var hit = byForm.GetProperty("results").EnumerateArray().Single(e => e.GetProperty("italian").GetString() == form);
        Assert.True(hit.GetProperty("local").GetBoolean());
        Assert.Equal(meaning, hit.GetProperty("means").GetString());
        var byMeaning = await J(await anon.GetAsync($"/v1/search?q={_run}grano"));
        Assert.Contains(byMeaning.GetProperty("results").EnumerateArray(), e => e.GetProperty("italian").GetString() == form);

        // la pagina: due indirizzi, mai ambigui. Una parola italiana scritta allo stesso modo è un'altra cosa.
        var page = await J(await anon.GetAsync($"/v1/word?local={form}"));
        Assert.True(page.GetProperty("results")[0].GetProperty("local").GetBoolean());
        Assert.Equal(meaning, page.GetProperty("results")[0].GetProperty("means").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/v1/word?it={form}")).StatusCode);
        var archive = await J(await anon.GetAsync("/v1/archive"));
        Assert.Contains(archive.GetProperty("words").EnumerateArray(), w => w.GetProperty("italian").GetString() == form && w.GetProperty("local").GetBoolean());

        // un'italiana con lo stesso nome convive
        await ActiveArchiveUnit(form);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync($"/v1/word?it={form}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync($"/v1/word?local={form}")).StatusCode);
    }

    [Fact]
    public async Task Le_parole_locali_hanno_segnalazioni_profilo_e_un_altra_lingua_che_aggiunge_la_sua_forma()
    {
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("c", curator: true);
        var form = _run + "locale2";
        var id = await Created(await Add(a, Local(form, "Una cosa [ESEMPIO].")));

        // «I miei contributi»: l'autore la vede, con cosa vuol dire e che è una parola locale
        var mine = (await J(await a.GetAsync("/v1/me/proposals"))).EnumerateArray().Single(p => p.GetProperty("id").GetString() == id.ToString());
        Assert.Equal("locali", mine.GetProperty("project").GetString());
        Assert.Equal("Una cosa [ESEMPIO].", mine.GetProperty("means").GetString());
        Assert.True(mine.GetProperty("added").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        // segnalazione di una forma approvata
        Assert.Equal(HttpStatusCode.NoContent, (await b.PostAsJsonAsync("/v1/reports", new { proposalId = id, reason = "spelling", note = "[ESEMPIO]" })).StatusCode);
        // «Aggiungi come lo dici tu» da un'altra lingua: una proposta sulla stessa unità
        var unit = await UnitOf(id);
        var other = await b.PostAsJsonAsync($"/v1/units/{unit.Id}/proposals", new { language = "src", text = "[ESEMPIO] " + form + "o", place = "Ozieri" });
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [Fact]
    public async Task Le_parole_aggiunte_non_si_propongono_a_nessuno_nemmeno_a_nucleo_finito()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var (v, _) = await SignIn("v");
        var anon = NewClient();
        var italian = _run + "nonproposta";
        var local = _run + "nonproposta2";
        var p1 = await Created(await Add(a, Italian("[ESEMPIO] " + italian + "x", italian)));
        var p2 = await Created(await Add(a, Local(local, "Una cosa [ESEMPIO].")));
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p1)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p2)).StatusCode);
        var addedUnit = (await UnitOf(p1)).Id;

        // il progetto locali non ha né avanzamento né «prossima»
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/v1/projects/locali/progress")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await v.GetAsync("/v1/projects/locali/next?language=sdc")).StatusCode);

        // la parola italiana aggiunta, accesa e senza forme nella lingua di chi traduce, non esce mai da /next: si salta finché finiscono
        for (var i = 0; i < 400; i++)
        {
            var next = await J(await v.GetAsync("/v1/projects/archivio/next?language=sro"));
            if (next.GetProperty("finished").GetBoolean()) break;
            var id = Guid.Parse(next.GetProperty("unit").GetProperty("id").GetString()!);
            Assert.NotEqual(addedUnit, id);
            Assert.Equal(HttpStatusCode.NoContent, (await v.PostAsJsonAsync($"/v1/units/{id}/skip", new { language = "sro" })).StatusCode);
        }
        // e nemmeno nel conto del nucleo
        var progress = await J(await anon.GetAsync("/v1/projects/archivio/progress"));
        var sdc = progress.GetProperty("languages").EnumerateArray().Single(l => l.GetProperty("code").GetString() == "sdc");
        Assert.Contains(sdc.GetProperty("inArchive").GetInt32().ToString(), new[] { sdc.GetProperty("inArchive").GetInt32().ToString() });
        await using var db = _pg.NewDb();
        Assert.Equal(await db.Units.CountAsync(u => u.ProjectId == ArchiveId && u.Active && u.Core), sdc.GetProperty("total").GetInt32());
    }

    // ---- il curatore ----------------------------------------------------------------------

    [Fact]
    public async Task Il_curatore_vede_la_coda_e_l_elenco_anche_delle_parole_spente_e_non_ne_vede_le_proposte_di_altre_lingue()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var word = _run + "incoda";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + word + "x", word, meaning: "Boh [ESEMPIO].")));
        var q = await J(await cur.GetAsync($"/v1/review?language=sdc&focus={id}"));
        Assert.True(q.GetProperty("unit").GetProperty("added").GetBoolean());
        Assert.False(q.GetProperty("unit").GetProperty("local").GetBoolean());
        Assert.Equal("nome", q.GetProperty("unit").GetProperty("context").GetString());
        Assert.Equal("Boh [ESEMPIO].", q.GetProperty("proposals")[0].GetProperty("means").GetString());
        var list = await J(await cur.GetAsync($"/v1/review/list?language=sdc&q={word}"));
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.True(list.GetProperty("items")[0].GetProperty("added").GetBoolean());
        var summary = await J(await cur.GetAsync("/v1/review/summary"));
        Assert.True(summary.GetProperty("languages")[0].GetProperty("pending").GetInt32() >= 1);
        // un curatore di un'altra lingua non la decide
        Assert.Equal(HttpStatusCode.Forbidden, (await Approve(a, id)).StatusCode);
    }

    [Fact]
    public async Task Approvando_il_curatore_corregge_la_parola_italiana_e_il_significato()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var wrong = _run + "sbagliata";
        var right = _run + "giusta";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + wrong + "x", wrong, meaning: "Prima.")));
        var res = await Approve(cur, id, new { italian = right, meaning = "Dopo." });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await using var db = _pg.NewDb();
        var unit = await UnitOf(id);
        Assert.Equal(right, unit.Text);
        Assert.True(unit.Active);
        Assert.Equal("Dopo.", (await db.WordDetails.SingleAsync(d => d.ProposalId == id)).Meaning);
        // il significato corretto è quello che esce in pubblico
        var page = await J(await NewClient().GetAsync("/v1/archive"));
        Assert.Contains(page.GetProperty("words").EnumerateArray(), w => w.GetProperty("italian").GetString() == right);

        // una parola che non è stata aggiunta da una persona non si corregge da qui
        var plain = await ActiveArchiveUnit(_run + "dellelenco");
        var other = await Created(await Add(a, Italian("[ESEMPIO] " + _run + "dellelenco", _run + "dellelenco")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Approve(cur, other, new { italian = "altra" })).StatusCode);
        Assert.NotEqual(plain, Guid.Empty);
    }

    [Fact]
    public async Task La_parola_italiana_gia_tradotta_in_un_altra_lingua_la_cambia_solo_l_amministratore()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var (admin, adminId) = await SignIn("ad", curator: true);
        await using (var db0 = _pg.NewDb()) await db0.Users.Where(u => u.Id == adminId).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsAdmin, true));
        var wrong = _run + "sbagliata2";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + wrong + "x", wrong, meaning: "Prima.")));
        var unit = await UnitOf(id);
        await using (var db = _pg.NewDb())
        {
            var other = await db.Languages.Where(l => l.Code != "sdc").Select(l => l.Code).FirstAsync();
            db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unit.Id, LanguageCode = other, Text = "[ESEMPIO] altra", Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        var right = _run + "giusta2";
        var res = await Approve(cur, id, new { italian = right });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("italian_is_admin_only", (await J(res)).GetProperty("error").GetString());
        Assert.Equal(wrong, (await UnitOf(id)).Text);
        // senza cambiare la parola italiana il curatore approva come sempre; l'amministratore la cambia
        Assert.Equal(HttpStatusCode.OK, (await Approve(admin, id, new { italian = right })).StatusCode);
        Assert.Equal(right, (await UnitOf(id)).Text);
    }

    [Fact]
    public async Task Il_curatore_unisce_una_parola_nuova_a_una_che_c_e_gia_e_la_parola_nuova_si_spegne()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var existing = await ActiveArchiveUnit(_run + "dispiacere", "verbo");
        var wrong = _run + "dispiacer";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + _run + "dispiaghere", wrong, category: "verbo")));
        var source = await UnitOf(id);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{id}/move", new { unitId = existing })).StatusCode);
        await using var db = _pg.NewDb();
        Assert.Equal(existing, (await db.Proposals.SingleAsync(p => p.Id == id)).UnitId);
        Assert.False((await db.Units.SingleAsync(u => u.Id == source.Id)).Active);

        // approvata lì, la forma è di quella parola
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        Assert.Contains("[ESEMPIO] " + _run + "dispiaghere", await (await NewClient().GetAsync($"/v1/word?it={_run}dispiacere")).Content.ReadAsStringAsync());
        Assert.False((await _pg.NewDb().Units.SingleAsync(u => u.Id == source.Id)).Active);
    }

    [Fact]
    public async Task Una_parola_locale_si_unisce_alla_parola_italiana_che_esiste()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var target = await ActiveArchiveUnit(_run + "cesto");
        var form = _run + "corbula3";
        var id = await Created(await Add(a, Local(form, "Un cesto.")));
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{id}/move", new { unitId = target })).StatusCode);
        Assert.Equal(target, (await UnitOf(id)).Id);
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/word?local={form}")).StatusCode);
        // una parola che non è stata aggiunta da una persona non si sposta su un'altra
        var plain = await ActiveArchiveUnit(_run + "unaltra");
        var other = await Created(await Add(a, Italian("[ESEMPIO] " + _run + "altra", _run + "unaltra")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cur.PostAsJsonAsync($"/v1/proposals/{other}/move", new { unitId = target })).StatusCode);
        Assert.NotEqual(plain, target);
    }

    [Fact]
    public async Task Correggendo_una_parola_approvata_si_cambiano_anche_italiano_e_significato_e_la_parola_resta_accesa()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var word = _run + "daaggiustare";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + word + "x", word, meaning: "Prima.")));
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        var res = await cur.PostAsJsonAsync($"/v1/proposals/{id}/correct", new { text = "[ESEMPIO] " + word + "x", meaning = "Dopo." });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var now = Guid.Parse((await J(res)).GetProperty("approvedId").GetString()!);
        await using var db = _pg.NewDb();
        Assert.Equal("Dopo.", (await db.WordDetails.SingleAsync(d => d.ProposalId == now)).Meaning);
        Assert.True((await UnitOf(now)).Active);
    }

    // ---- i caricamenti non toccano le parole aggiunte ---------------------------------------

    [Fact]
    public async Task I_caricamenti_dell_elenco_non_spengono_non_accendono_e_non_raddoppiano_le_parole_aggiunte()
    {
        var slug = "v" + Guid.NewGuid().ToString("N")[..10];
        var projectId = Guid.NewGuid();
        Guid on, off;
        await using (var db = _pg.NewDb())
        {
            db.Projects.Add(new Project { Id = projectId, Slug = slug, Name = "Prova", AllowsVariants = true });
            db.Units.Add(new Unit { Id = on = Guid.NewGuid(), ProjectId = projectId, Text = "[ESEMPIO] accesa", Context = "nome", Section = "Nomi", Active = true, AddedByPeople = true });
            db.Units.Add(new Unit { Id = off = Guid.NewGuid(), ProjectId = projectId, Text = "[ESEMPIO] in attesa", Context = "nome", Section = "Nomi", Active = false, AddedByPeople = true });
            db.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = projectId, Text = "[ESEMPIO] dell'elenco", Context = "nome", Section = "Nomi", Active = true });
            await db.SaveChangesAsync();
        }
        for (var round = 0; round < 2; round++)      // ripetuto: sempre lo stesso risultato
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LimbasDb>();
            var importer = new SourceImporter(db, TimeProvider.System);
            var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == projectId);
            // L'elenco non le ha, ne ha una uguale a quella in attesa e una nuova
            var upload = new Limbas.Contracts.SourceUpload("r" + round, new List<Limbas.Contracts.SourceUnit>
            {
                new("[ESEMPIO] in attesa", "nome", "Nomi", null, 5, []),
                new("[ESEMPIO] nuova", "nome", "Nomi", null, 5, []),
                new("[ESEMPIO] dell'elenco", "nome", "Nomi", null, 5, []),
            }, []);
            await importer.ImportAsync(project, upload, force: true, CancellationToken.None);
        }
        await using var check = _pg.NewDb();
        var units = await check.Units.Where(u => u.ProjectId == projectId).ToListAsync();
        Assert.Equal(4, units.Count);                                                  // niente doppione di «in attesa»
        Assert.True(units.Single(u => u.Id == on).Active);                             // non spenta, benché l'elenco non la nomini
        Assert.False(units.Single(u => u.Id == off).Active);                           // non accesa, benché l'elenco la nomini
        Assert.Equal(0, units.Single(u => u.Id == off).Priority);                      // e non cambiata
        Assert.True(units.Single(u => u.Text == "[ESEMPIO] nuova").Active);
    }

    [Fact]
    public async Task Il_database_tiene_la_regola_anche_se_la_proposta_cambia_per_altre_strade()
    {
        // La regola sta nel trigger: una proposta che cambia stato o unità, o sparisce, aggiorna la parola.
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("c", curator: true);
        var word = _run + "trigger";
        var id = await Created(await Add(a, Italian("[ESEMPIO] " + word + "x", word)));
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id)).StatusCode);
        var unit = (await UnitOf(id)).Id;
        await using var db = _pg.NewDb();
        await db.Proposals.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Superseded));
        Assert.False((await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit)).Active);
        await db.Proposals.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Approved));
        Assert.True((await db.Units.AsNoTracking().SingleAsync(u => u.Id == unit)).Active);
        // una parola dell'elenco, invece, non è toccata dal trigger
        var plain = await ActiveArchiveUnit(_run + "elenco2");
        var other = await Created(await Add(a, Italian("[ESEMPIO] " + _run + "e2", _run + "elenco2")));
        await db.Proposals.Where(p => p.Id == other).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Rejected));
        Assert.True((await db.Units.AsNoTracking().SingleAsync(u => u.Id == plain)).Active);
    }

    // ---- «altro significato», parole dell'elenco spente, accenti ---------------------------------

    [Fact]
    public async Task Intendo_un_altro_significato_crea_o_ritrova_l_unita_con_quella_categoria_e_vuole_cosa_vuol_dire()
    {
        var (a, _) = await SignIn("a");
        var word = _run + "altro";
        var existing = await ActiveArchiveUnit(word, "nome f");
        Dictionary<string, string> Other(string cat, string? cosa, string? unit = null)
        {
            var f = Italian("[ESEMPIO] " + word + "x" + cat, word, cat, cosa, unit); f["newMeaning"] = "true"; return f;
        }
        // un significato solo: senza cosa vuol dire non passa, e non finisce in quello che c'è
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, Other("verbo", null, existing.ToString()))).StatusCode);
        var p1 = await Created(await Add(a, Other("verbo", "Fare [ESEMPIO].", existing.ToString())));
        var u1 = await UnitOf(p1);
        Assert.NotEqual(existing, u1.Id);
        Assert.Equal("verbo", u1.Context);
        Assert.True(u1.AddedByPeople);
        Assert.False(u1.Active);
        // la stessa categoria di una parola accesa («nome» = «nome f»): la proposta va lì e il significato resta sulla proposta
        var p2 = await Created(await Add(a, Other("nome", "Un altro nome [ESEMPIO].", existing.ToString())));
        Assert.Equal(existing, (await UnitOf(p2)).Id);
        await using (var db = _pg.NewDb()) Assert.Equal("Un altro nome [ESEMPIO].", (await db.WordDetails.SingleAsync(d => d.ProposalId == p2)).Meaning);
        // con più significati accesi non si torna a meaning_required
        await ActiveArchiveUnit(word, "aggettivo");
        var p3 = await Created(await Add(a, Other("altro", "Ancora [ESEMPIO].")));
        Assert.Equal("altro", (await UnitOf(p3)).Context);
        Assert.Equal(HttpStatusCode.Conflict, (await Add(a, Italian("[ESEMPIO] " + word + "y", word))).StatusCode);
    }

    [Fact]
    public async Task Una_parola_dell_elenco_spenta_si_puo_aggiungere_e_diventa_aggiunta_da_una_persona()
    {
        var users = new List<HttpClient>();
        for (var i = 0; i < 5; i++) users.Add((await SignIn("o" + i)).Client);
        var (cur, _) = await SignIn("c", curator: true);
        var word = _run + "oliare";
        Guid off;
        await using (var db = _pg.NewDb())
        {
            var u = new Unit { Id = off = Guid.NewGuid(), ProjectId = ArchiveId, Text = word, Context = "verbo", Section = "Verbi", Active = false };
            db.Units.Add(u);
            await db.SaveChangesAsync();
        }
        Assert.Empty(await WhereVisible(word));
        var results = await Task.WhenAll(users.Select((c, i) => Add(c, Italian("[ESEMPIO] " + word + i, word, category: ""))));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        await using (var db = _pg.NewDb())
        {
            Assert.Equal(1, await db.Units.CountAsync(u => u.ProjectId == ArchiveId && u.Text == word));
            var u = await db.Units.SingleAsync(x => x.Id == off);
            Assert.True(u.AddedByPeople);
            Assert.False(u.Active);
            Assert.Equal(5, await db.Proposals.CountAsync(p => p.UnitId == off));
        }
        Assert.Empty(await WhereVisible(word));
        var id = (await Task.WhenAll(users.Take(1).Select(async c => await c.GetFromJsonAsync<JsonElement>("/v1/me/proposals")))).First()[0].GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, Guid.Parse(id))).StatusCode);
        Assert.Contains("word", await WhereVisible(word));
    }

    [Fact]
    public async Task Le_parole_si_confrontano_senza_accenti_e_vince_la_identica()
    {
        var (a, _) = await SignIn("a");
        var eta = await ActiveArchiveUnit(_run + "età");
        var anon = NewClient();
        var s = await J(await anon.GetAsync($"/v1/words/suggest?q={Uri.EscapeDataString(_run + "eta")}"));
        Assert.Equal(_run + "età", s.GetProperty("words")[0].GetProperty("text").GetString());
        // «eta» senza unitId e con unitId: va sulla parola che c'è, senza chiedere la categoria
        var p1 = await Created(await Add(a, Italian("[ESEMPIO] " + _run + "e1", _run + "eta", category: "")));
        Assert.Equal(eta, (await UnitOf(p1)).Id);
        var p2 = await Created(await Add(a, Italian("[ESEMPIO] " + _run + "e2", _run + "eta", category: "", unitId: eta.ToString())));
        Assert.Equal(eta, (await UnitOf(p2)).Id);
        // un'unità di un'altra parola non vale come unitId
        var altra = await ActiveArchiveUnit(_run + "altra");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Add(a, Italian("[ESEMPIO] " + _run + "e3", _run + "eta", unitId: altra.ToString()))).StatusCode);
        // pero e però: «pero» è quella identica
        var pero = await ActiveArchiveUnit(_run + "pero");
        await ActiveArchiveUnit(_run + "però");
        var p3 = await Created(await Add(a, Italian("[ESEMPIO] " + _run + "e4", _run + "pero", category: "")));
        Assert.Equal(pero, (await UnitOf(p3)).Id);
        var res = await Add(a, Italian("[ESEMPIO] " + _run + "e5", _run + "pèro", category: ""));
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);      // né identica né una sola: serve scegliere
        Assert.Equal(2, (await J(res)).GetProperty("meanings").GetArrayLength());
    }
}

internal static class FormExtensions
{
    public static MultipartFormDataContent With(this MultipartFormDataContent content, Dictionary<string, string> fields)
    {
        foreach (var (k, v) in fields) content.Add(new StringContent(v), k);
        return content;
    }
}
