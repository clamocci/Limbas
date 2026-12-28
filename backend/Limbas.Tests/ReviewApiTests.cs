// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

[Collection("pg")]
public class ReviewApiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _slug = "t" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _token = ProjectTokens.Generate();
    private readonly Guid _projectId = Guid.NewGuid();

    public ReviewApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000" }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _projectId, Slug = _slug, Name = "Prova", UploadTokenHash = ProjectTokens.Hash(_token) });
        db.SaveChanges();
        // Il DB è condiviso fra le classi di test e la coda è per lingua: si tolgono le proposte in attesa lasciate da altri.
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending)
            .ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
    }

    public void Dispose() => _factory.Dispose();

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient NewClient() { var c = _factory.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }

    private static object U(string text, int priority, params string[] keys) => new
    { text, context = "", section = "Home", note = "nota", priority, keys = keys.Select(k => new { app = "x", key = k }).ToArray() };

    private async Task Load(params object[] units)
    {
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/v1/projects/{_slug}/source", new { sourceRevision = "r", units, existing = Array.Empty<object>() })).StatusCode);
    }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(HttpClient Client, Guid UserId, string Email)> SignIn(string tag, string? nickname = null, bool showName = true, string[]? curator = null, bool admin = false)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = nickname ?? $"{tag}-{Guid.NewGuid():N}"[..12], showName, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        foreach (var l in curator ?? []) db.Curators.Add(new Curator { UserId = id, LanguageCode = l });
        if (admin) await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        await db.SaveChangesAsync();
        return (c, id, email);
    }

    private async Task<Guid> UnitIdByKey(string key)
    {
        await using var db = _pg.NewDb();
        return await db.UnitKeys.Where(k => k.ProjectId == _projectId && k.Key == key).Select(k => k.UnitId).SingleAsync();
    }

    private async Task<Guid> Propose(HttpClient c, string key, string text, string lang = "sdc")
    {
        var res = await c.PostAsJsonAsync($"/v1/units/{await UnitIdByKey(key)}/proposals", new { language = lang, text });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return Guid.Parse((await J(res)).GetProperty("id").GetString()!);
    }

    private Task<HttpResponseMessage> Approve(HttpClient c, Guid id, string? text = null) => c.PostAsJsonAsync($"/v1/proposals/{id}/approve", new { text });
    private Task<HttpResponseMessage> Reject(HttpClient c, Guid id, string? reason) => c.PostAsJsonAsync($"/v1/proposals/{id}/reject", new { reason });
    private Task<HttpResponseMessage> Undo(HttpClient c, Guid id) => c.PostAsync($"/v1/proposals/{id}/undo", null);
    private async Task<JsonElement> Queue(HttpClient c, string lang = "sdc", string? extra = null) => await J(await c.GetAsync($"/v1/review?language={lang}{extra}"));
    private async Task<JsonElement> Catalog(string lang = "sdc") => await J(await _factory.CreateClient().GetAsync($"/v1/catalogs/{_slug}/{lang}/latest"));
    private async Task<ProposalStatus> Status(Guid id) { await using var db = _pg.NewDb(); return (await db.Proposals.SingleAsync(p => p.Id == id)).Status; }

    // ---- chi può decidere ------------------------------------------------------------------------

    [Fact]
    public async Task Senza_sessione_401_e_un_volontario_qualsiasi_non_vede_ne_decide()
    {
        await Load(U("Uno", 1, "A"));
        var (autore, _, _) = await SignIn("a");
        var pid = await Propose(autore, "A", "[ESEMPIO] uno");
        var anon = NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/v1/review?language=sdc")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Approve(anon, pid)).StatusCode);
        foreach (var r in new[] { await autore.GetAsync("/v1/review?language=sdc"), await Approve(autore, pid), await Reject(autore, pid, "no"), await Undo(autore, pid) })
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(pid));
    }

    [Fact]
    public async Task Un_curatore_non_decide_su_una_lingua_non_sua()
    {
        await Load(U("Uno", 1, "A"));
        var (autore, _, _) = await SignIn("a");
        var pid = await Propose(autore, "A", "[ESEMPIO] uno");
        var (altroCuratore, _, _) = await SignIn("c-src", curator: ["src"]);        // curatore del logudorese, non del sassarese
        Assert.Equal(HttpStatusCode.Forbidden, (await altroCuratore.GetAsync("/v1/review?language=sdc")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Approve(altroCuratore, pid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Approve(altroCuratore, pid, "[ESEMPIO] corretta")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Reject(altroCuratore, pid, "no")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await altroCuratore.GetAsync("/v1/review?language=src")).StatusCode);       // la sua lingua sì
        Assert.Equal(ProposalStatus.Pending, await Status(pid));
        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.ProposalEvents.CountAsync(e => e.ProposalId == pid && e.ToStatus != ProposalStatus.Pending));
    }

    [Fact]
    public async Task L_amministratore_senza_essere_curatore_non_decide()
    {
        await Load(U("Uno", 1, "A"));
        var (autore, _, _) = await SignIn("a");
        var pid = await Propose(autore, "A", "[ESEMPIO] uno");
        var (admin, _, _) = await SignIn("adm", admin: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/v1/review?language=sdc")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Approve(admin, pid)).StatusCode);
    }

    // ---- la coda ---------------------------------------------------------------------------------

    [Fact]
    public async Task La_coda_mostra_una_frase_con_le_proposte_i_sostegni_e_rispetta_il_consenso_sul_nome()
    {
        await Load(U("Alta", 100, "A"), U("Bassa", 1, "B"));
        var (c, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (p1, _, _) = await SignIn("p1", nickname: "Gavino P.", showName: true);
        var (p2, _, _) = await SignIn("p2", nickname: "Segreto", showName: false);
        var (v, _, _) = await SignIn("v", nickname: "Maria S.");
        var primo = await Propose(p1, "A", "[ESEMPIO] alta uno");
        await Propose(p2, "A", "[ESEMPIO] alta due");
        await Propose(p1, "B", "[ESEMPIO] bassa");
        await v.PostAsync($"/v1/proposals/{primo}/support", null);

        var q = await Queue(c);
        Assert.Equal("Alta", q.GetProperty("unit").GetProperty("text").GetString());
        Assert.Equal(2, q.GetProperty("remaining").GetInt32());
        var props = q.GetProperty("proposals").EnumerateArray().ToList();
        Assert.Equal(2, props.Count);
        Assert.Equal("[ESEMPIO] alta uno", props[0].GetProperty("text").GetString());           // prima la più sostenuta
        Assert.Equal("Gavino P.", props[0].GetProperty("author").GetString());
        Assert.Equal(["Maria S."], props[0].GetProperty("supporters").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("una persona", props[1].GetProperty("author").GetString());              // nome non pubblico: non si vede
        Assert.DoesNotContain("@", q.GetRawText());

        var saltata = await Queue(c, extra: $"&exclude={q.GetProperty("unit").GetProperty("id").GetString()}");
        Assert.Equal("Bassa", saltata.GetProperty("unit").GetProperty("text").GetString());
        var cerca = await Queue(c, extra: "&q=bassa");
        Assert.Equal("Bassa", cerca.GetProperty("unit").GetProperty("text").GetString());
        Assert.Equal(1, cerca.GetProperty("remaining").GetInt32());
        Assert.True((await Queue(c, extra: "&q=nessunrisultato")).GetProperty("finished").GetBoolean());
    }

    // ---- approvare ---------------------------------------------------------------------------------

    [Fact]
    public async Task Approvare_mette_la_frase_nel_catalogo_scarta_le_altre_e_scrive_la_storia()
    {
        await Load(U("Uno {{name}}", 1, "A"));
        var (cur, curId, _) = await SignIn("cur", curator: ["sdc"]);
        var (a1, a1Id, _) = await SignIn("a1", nickname: "Gavino P.");
        var (a2, _, _) = await SignIn("a2", nickname: "Maria S.");
        var scelta = await Propose(a1, "A", "[ESEMPIO] uno {{name}}");
        var altra = await Propose(a2, "A", "[ESEMPIO] altro {{name}}");

        var res = await Approve(cur, scelta);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(ProposalStatus.Approved, await Status(scelta));
        Assert.Equal(ProposalStatus.Superseded, await Status(altra));                              // D13: un'altra è stata scelta

        var cat = await Catalog();
        Assert.Equal("[ESEMPIO] uno {{name}}", cat.GetProperty("entries").GetProperty("x").GetProperty("A").GetString());
        Assert.Equal(["Gavino P."], cat.GetProperty("contributors").EnumerateArray().Select(e => e.GetString()));

        await using var db = _pg.NewDb();
        var p = await db.Proposals.SingleAsync(x => x.Id == scelta);
        Assert.Equal(curId, p.CuratorId);
        Assert.NotNull(p.DecidedAt);
        var ev = await db.ProposalEvents.Where(e => e.ProposalId == scelta).OrderBy(e => e.At).ToListAsync();
        Assert.Contains(ev, e => e.ToStatus == ProposalStatus.Approved && e.ActorId == curId);
        Assert.Contains(await db.ProposalEvents.Where(e => e.ProposalId == altra).ToListAsync(), e => e.ToStatus == ProposalStatus.Superseded && e.ActorId == curId);
        Assert.Equal("approved", (await J(await a1.GetAsync("/v1/me/proposals"))).EnumerateArray().Single().GetProperty("status").GetString());
        Assert.Equal("superseded", (await J(await a2.GetAsync("/v1/me/proposals"))).EnumerateArray().Single().GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(cur, scelta)).StatusCode);              // già decisa
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(cur, altra)).StatusCode);
    }

    [Fact]
    public async Task Approvare_una_nuova_sostituisce_la_vecchia_approvata_e_ne_resta_una_sola()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var vecchia = await Propose(a, "A", "[ESEMPIO] vecchia");
        await Approve(cur, vecchia);
        var unit = await UnitIdByKey("A");
        var nuova = Guid.NewGuid();
        await using (var db = _pg.NewDb())          // un'importazione in attesa su una frase già approvata
        {
            db.Proposals.Add(new Proposal { Id = nuova, UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] nuova", Origin = ProposalOrigin.Import, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, nuova)).StatusCode);
        Assert.Equal(ProposalStatus.Superseded, await Status(vecchia));
        await using var db2 = _pg.NewDb();
        Assert.Equal(1, await db2.Proposals.CountAsync(p => p.UnitId == unit && p.LanguageCode == "sdc" && p.Status == ProposalStatus.Approved));
    }

    [Fact]
    public async Task Correggi_e_approva_crea_una_proposta_del_curatore_collegata_e_ringrazia_entrambi()
    {
        await Load(U("Uno {{name}}", 1, "A"));
        var (cur, curId, _) = await SignIn("cur", nickname: "Tore", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a", nickname: "Gavino P.");
        var orig = await Propose(a, "A", "[ESEMPIO] uno {{name}}");

        var sbagliata = await Approve(cur, orig, "[ESEMPIO] senza segnaposto");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sbagliata.StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(orig));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Approve(cur, orig, "[ESEMPIO] <script>x</script> {{name}}")).StatusCode);

        var res = await Approve(cur, orig, "[ESEMPIO] uno corretto {{name}}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var nuovaId = Guid.Parse((await J(res)).GetProperty("approvedId").GetString()!);
        Assert.NotEqual(orig, nuovaId);
        await using (var db = _pg.NewDb())
        {
            var nuova = await db.Proposals.SingleAsync(p => p.Id == nuovaId);
            Assert.Equal(ProposalStatus.Approved, nuova.Status);
            Assert.Equal(orig, nuova.OriginalProposalId);
            Assert.Equal(curId, nuova.AuthorId);
        }
        Assert.Equal(ProposalStatus.Superseded, await Status(orig));
        var miei = (await J(await a.GetAsync("/v1/me/proposals"))).EnumerateArray().Single();
        Assert.Equal("approved_corrected", miei.GetProperty("status").GetString());
        Assert.Equal("[ESEMPIO] uno corretto {{name}}", miei.GetProperty("correctedText").GetString());
        var cat = await Catalog();
        Assert.Equal("[ESEMPIO] uno corretto {{name}}", cat.GetProperty("entries").GetProperty("x").GetProperty("A").GetString());
        Assert.Equal(["Gavino P.", "Tore"], cat.GetProperty("contributors").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Una_correzione_uguale_all_originale_e_un_approvazione_semplice()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var orig = await Propose(a, "A", "[ESEMPIO] uno");
        var res = await Approve(cur, orig, "[ESEMPIO] uno");
        Assert.Equal(orig, Guid.Parse((await J(res)).GetProperty("approvedId").GetString()!));
        Assert.Equal(ProposalStatus.Approved, await Status(orig));
    }

    private async Task NoCurators() { await using var db = _pg.NewDb(); await db.Curators.ExecuteDeleteAsync(); }

    [Fact]
    public async Task L_unico_curatore_della_lingua_decide_la_propria_proposta_e_resta_scritto()
    {
        await NoCurators();
        await Load(U("Uno", 1, "A"));
        var (cur, curId, _) = await SignIn("cur", curator: ["sdc"]);
        var mia = await Propose(cur, "A", "[ESEMPIO] uno");
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, mia)).StatusCode);
        await using var db = _pg.NewDb();
        var ev = await db.ProposalEvents.SingleAsync(e => e.ProposalId == mia && e.ToStatus == ProposalStatus.Approved);
        Assert.Equal(curId, ev.ActorId);
        Assert.Equal("autoapprovazione", ev.Reason);
        var riga = await db.StaffActions.SingleAsync(a => a.ProposalId == mia);
        Assert.Equal((StaffActionKinds.SelfDecision, curId, "sdc"), (riga.Kind, riga.ActorId, riga.LanguageCode));
    }

    [Fact]
    public async Task Con_un_altro_curatore_la_propria_proposta_non_si_approva_ne_si_rifiuta_ne_si_corregge()
    {
        await NoCurators();
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var mia = await Propose(cur, "A", "[ESEMPIO] uno");
        var (altro, altroId, _) = await SignIn("cur2", curator: ["sdc"]);
        foreach (var r in new[] { await Approve(cur, mia), await Approve(cur, mia, "[ESEMPIO] due"), await Reject(cur, mia, "no") })
        {
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Equal("own_proposal", (await J(r)).GetProperty("error").GetString());
        }
        Assert.Equal(ProposalStatus.Pending, await Status(mia));
        // un altro curatore sospeso non conta: si torna all'unico curatore
        await using (var db = _pg.NewDb()) await db.Users.Where(u => u.Id == altroId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, mia)).StatusCode);
    }

    [Fact]
    public async Task Il_registro_dice_chi_cosa_e_perche_e_non_si_riscrive()
    {
        var (admin, adminId, _) = await SignIn("adm", nickname: "Capo registro", admin: true);
        var (_, volId, _) = await SignIn("vol", nickname: "Da registrare");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/v1/admin/users/{volId}/suspend", new { suspended = true, reason = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/v1/admin/users/{volId}/suspend", new { suspended = true, reason = "[ESEMPIO] motivo" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/v1/admin/users/{volId}/suspend", new { suspended = true, reason = "di nuovo" })).StatusCode);
        var users = await J(await admin.GetAsync("/v1/admin/users?q=Da%20registrare"));
        Assert.NotEqual(JsonValueKind.Null, users[0].GetProperty("suspendedAt").ValueKind);
        await admin.PostAsJsonAsync($"/v1/admin/users/{volId}/suspend", new { suspended = false });

        var reg = await J(await admin.GetAsync("/v1/admin/register?filter=suspensions"));
        var mie = reg.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("actor").GetString() == "Capo registro").ToList();
        Assert.Equal([StaffActionKinds.UserReinstated, StaffActionKinds.UserSuspended], mie.Select(i => i.GetProperty("kind").GetString()));
        Assert.Equal("[ESEMPIO] motivo", mie[1].GetProperty("reason").GetString());
        Assert.Equal("Da registrare", mie[1].GetProperty("target").GetString());

        var (vol, _, _) = await SignIn("x");
        Assert.Equal(HttpStatusCode.Forbidden, (await vol.GetAsync("/v1/admin/register")).StatusCode);
        await using var db = _pg.NewDb();
        await Assert.ThrowsAnyAsync<Exception>(() => db.StaffActions.Where(a => a.ActorId == adminId).ExecuteDeleteAsync());
        await Assert.ThrowsAnyAsync<Exception>(() => db.StaffActions.Where(a => a.ActorId == adminId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Reason, "altro")));
    }

    [Fact]
    public async Task Due_approvazioni_insieme_sulla_stessa_frase_ne_lasciano_una_sola()
    {
        for (var giro = 0; giro < 5; giro++)
        {
            var chiave = "K" + giro;
            await Load(Enumerable.Range(0, giro + 1).Select(i => U("Frase " + i, 1, "K" + i)).ToArray());
            var (cur1, _, _) = await SignIn("cur1", curator: ["sdc"]);
            var (cur2, _, _) = await SignIn("cur2", curator: ["sdc"]);
            var (a1, _, _) = await SignIn("a1");
            var (a2, _, _) = await SignIn("a2");
            var p1 = await Propose(a1, chiave, $"[ESEMPIO] uno {giro}");
            var p2 = await Propose(a2, chiave, $"[ESEMPIO] due {giro}");

            var risposte = await Task.WhenAll(Approve(cur1, p1), Approve(cur2, p2), Approve(cur1, p2), Approve(cur2, p1));
            var codici = risposte.Select(r => r.StatusCode).ToList();
            Assert.Equal(1, codici.Count(c => c == HttpStatusCode.OK));                           // una sola vince
            Assert.Equal(3, codici.Count(c => c == HttpStatusCode.Conflict));                     // le altre: già decisa
            await using var db = _pg.NewDb();
            var unit = await UnitIdByKey(chiave);
            Assert.Equal(1, await db.Proposals.CountAsync(p => p.UnitId == unit && p.LanguageCode == "sdc" && p.Status == ProposalStatus.Approved));
            Assert.Equal(1, await db.Proposals.CountAsync(p => p.UnitId == unit && p.LanguageCode == "sdc" && p.Status == ProposalStatus.Superseded));
        }
    }

    // ---- rifiutare -----------------------------------------------------------------------------------

    [Fact]
    public async Task Il_rifiuto_chiede_un_motivo_e_l_autore_lo_legge()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, curId, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var pid = await Propose(a, "A", "[ESEMPIO] uno");
        foreach (var vuoto in new[] { null, "", "   " })
            Assert.Equal(HttpStatusCode.BadRequest, (await Reject(cur, pid, vuoto)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Reject(cur, pid, new string('x', 501))).StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(pid));

        Assert.Equal(HttpStatusCode.NoContent, (await Reject(cur, pid, "Grafia non corretta")).StatusCode);
        var miei = (await J(await a.GetAsync("/v1/me/proposals"))).EnumerateArray().Single();
        Assert.Equal("rejected", miei.GetProperty("status").GetString());
        Assert.Equal("Grafia non corretta", miei.GetProperty("rejectionReason").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Reject(cur, pid, "ancora")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Approve(cur, pid)).StatusCode);
        Assert.False((await Catalog()).GetProperty("entries").EnumerateObject().Any());
        await using var db = _pg.NewDb();
        Assert.Equal(curId, (await db.ProposalEvents.SingleAsync(e => e.ProposalId == pid && e.ToStatus == ProposalStatus.Rejected)).ActorId);
        // chi è stato rifiutato può riprovare con un'altra proposta (nessun blocco)
        Assert.Equal(HttpStatusCode.Created, (await a.PostAsJsonAsync($"/v1/units/{await UnitIdByKey("A")}/proposals", new { language = "sdc", text = "[ESEMPIO] uno bis" })).StatusCode);
    }

    // ---- annullare ---------------------------------------------------------------------------------

    [Fact]
    public async Task Annullare_una_approvazione_rimette_tutto_com_era()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var (b, _, _) = await SignIn("b");
        var scelta = await Propose(a, "A", "[ESEMPIO] uno");
        var altra = await Propose(b, "A", "[ESEMPIO] due");
        await Approve(cur, scelta);

        Assert.Equal(HttpStatusCode.NoContent, (await Undo(cur, scelta)).StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(scelta));
        Assert.Equal(ProposalStatus.Pending, await Status(altra));
        Assert.False((await Catalog()).GetProperty("entries").EnumerateObject().Any());
        Assert.Equal(2, (await Queue(cur)).GetProperty("proposals").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Undo(cur, scelta)).StatusCode);                // già annullata
    }

    [Fact]
    public async Task Annullare_un_rifiuto_la_rimette_in_attesa()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var pid = await Propose(a, "A", "[ESEMPIO] uno");
        await Reject(cur, pid, "no");
        Assert.Equal(HttpStatusCode.NoContent, (await Undo(cur, pid)).StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(pid));
        Assert.Null((await J(await a.GetAsync("/v1/me/proposals"))).EnumerateArray().Single().GetProperty("rejectionReason").GetString());
    }

    [Fact]
    public async Task Annullare_una_correzione_ritira_la_proposta_del_curatore_e_rimette_in_attesa_l_originale()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var orig = await Propose(a, "A", "[ESEMPIO] uno");
        var nuova = Guid.Parse((await J(await Approve(cur, orig, "[ESEMPIO] uno corretto"))).GetProperty("approvedId").GetString()!);
        Assert.Equal(HttpStatusCode.NoContent, (await Undo(cur, nuova)).StatusCode);
        Assert.Equal(ProposalStatus.Withdrawn, await Status(nuova));
        Assert.Equal(ProposalStatus.Pending, await Status(orig));
        Assert.False((await Catalog()).GetProperty("entries").EnumerateObject().Any());
    }

    [Fact]
    public async Task Annullare_non_si_puo_dopo_10_minuti_ne_per_un_altro_curatore_ne_dopo_una_nuova_decisione()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (altro, _, _) = await SignIn("cur2", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var p1 = await Propose(a, "A", "[ESEMPIO] uno");
        await Approve(cur, p1);
        Assert.Equal(HttpStatusCode.Conflict, (await Undo(altro, p1)).StatusCode);                  // non l'ha decisa lui

        await using (var db = _pg.NewDb())
            await db.Proposals.Where(p => p.Id == p1).ExecuteUpdateAsync(s => s.SetProperty(p => p.DecidedAt, DateTimeOffset.UtcNow.AddMinutes(-11)));
        Assert.Equal(HttpStatusCode.Conflict, (await Undo(cur, p1)).StatusCode);                    // troppo tardi
        Assert.Equal(ProposalStatus.Approved, await Status(p1));

        // una nuova decisione sulla stessa frase: la vecchia non si può più annullare
        var (b, _, _) = await SignIn("b");
        var unit = await UnitIdByKey("A");
        var p2 = Guid.NewGuid();
        await using (var db = _pg.NewDb())
        {
            db.Proposals.Add(new Proposal { Id = p2, UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] due", Origin = ProposalOrigin.Import, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await db.Proposals.Where(p => p.Id == p1).ExecuteUpdateAsync(s => s.SetProperty(p => p.DecidedAt, DateTimeOffset.UtcNow));
        }
        await Approve(cur, p2);
        Assert.Equal(HttpStatusCode.Conflict, (await Undo(cur, p1)).StatusCode);                    // p1 non è più approvata
        Assert.Equal(ProposalStatus.Approved, await Status(p2));
    }

    [Fact]
    public async Task Annullare_un_rifiuto_non_si_puo_se_la_frase_ha_gia_una_approvata()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var p1 = await Propose(a, "A", "[ESEMPIO] uno");
        var p2 = await Propose(a, "A", "[ESEMPIO] due");
        Assert.Equal(HttpStatusCode.NoContent, (await Reject(cur, p1, "no")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p2)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Undo(cur, p1)).StatusCode);
        Assert.Equal(ProposalStatus.Rejected, await Status(p1));
        Assert.Equal(ProposalStatus.Approved, await Status(p2));
    }

    [Fact]
    public async Task La_coda_conta_le_decisioni_delle_ultime_24_ore()
    {
        await Load(U("Uno", 2, "A"), U("Due", 1, "B"));
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var (a, _, _) = await SignIn("a");
        var p1 = await Propose(a, "A", "[ESEMPIO] uno");
        var p2 = await Propose(a, "B", "[ESEMPIO] due");
        Assert.Equal(0, (await Queue(cur)).GetProperty("decidedToday").GetInt32());
        await Approve(cur, p1);
        await Reject(cur, p2, "no");
        var q = await Queue(cur);
        Assert.Equal(2, q.GetProperty("decidedToday").GetInt32());
        Assert.True(q.GetProperty("finished").GetBoolean());
    }

    // ---- amministrazione ---------------------------------------------------------------------------------

    [Fact]
    public async Task Le_rotte_dell_amministratore_sono_solo_per_l_amministratore()
    {
        var (vol, _, _) = await SignIn("vol");
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().GetAsync("/v1/admin/curators")).StatusCode);
        foreach (var c in new[] { vol, cur })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/v1/admin/curators")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/v1/admin/invitations", new { email = "x@esempio.it", language = "sdc" })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync($"/v1/admin/invitations/{Guid.NewGuid()}/withdraw", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/v1/admin/users")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync($"/v1/admin/users/{Guid.NewGuid()}/suspend", new { suspended = true })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync($"/v1/admin/curators/{Guid.NewGuid()}/sdc/remove", new { reason = "x" })).StatusCode);
        }
    }

    private string InvitationLink(string email) =>
        Regex.Match(_mail.Sent.Last(m => m.To == email && m.Body.Contains("/invito/")).Body, @"invito/\?id=([0-9a-f\-]{36})").Groups[1].Value;

    private static Task<HttpResponseMessage> Invite(HttpClient admin, string email, string language = "sdc") =>
        admin.PostAsJsonAsync("/v1/admin/invitations", new { email, language });

    private static Task<HttpResponseMessage> Accept(HttpClient c, string id, bool rules = true) =>
        c.PostAsJsonAsync($"/v1/invitations/{id}/accept", new { acceptRules = rules });

    [Fact]
    public async Task L_amministratore_invita_la_persona_accetta_le_regole_e_poi_si_puo_togliere()
    {
        var (admin, _, _) = await SignIn("adm", admin: true);
        var (c, userId0, nuovo) = await SignIn("nuovo");
        var (altro, _, _) = await SignIn("altro");
        Assert.Equal(HttpStatusCode.BadRequest, (await Invite(admin, "no")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Invite(admin, nuovo, "zzz")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Invite(admin, nuovo.ToUpperInvariant())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Invite(admin, nuovo)).StatusCode);   // ripetere rinnova lo stesso invito
        var id = InvitationLink(nuovo);

        var lista = await J(await admin.GetAsync("/v1/admin/curators"));
        Assert.Single(lista.GetProperty("invitations").EnumerateArray(), i => i.GetProperty("email").GetString() == nuovo);
        Assert.DoesNotContain(lista.GetProperty("curators").EnumerateArray(), x => x.GetProperty("email").GetString() == nuovo);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/v1/review?language=sdc")).StatusCode);        // finché non accetta non è curatore

        // l'invito è solo per quell'email
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().GetAsync($"/v1/invitations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await altro.GetAsync($"/v1/invitations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Accept(altro, id)).StatusCode);
        Assert.Equal("pending", (await J(await c.GetAsync($"/v1/invitations/{id}"))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Accept(c, id, rules: false)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Accept(c, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Accept(c, id)).StatusCode);
        Assert.Equal(["sdc"], (await J(await c.GetAsync("/v1/me"))).GetProperty("curatorLanguages").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/v1/review?language=sdc")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Invite(admin, nuovo)).StatusCode);
        await using (var db = _pg.NewDb())
        {
            Assert.NotNull((await db.Curators.SingleAsync(x => x.UserId == userId0)).RulesVersion);
            // nel registro non finisce mai l'email: si legge dall'invito
            Assert.All(await db.StaffActions.ToListAsync(), x => Assert.DoesNotContain("@", (x.Detail ?? "") + (x.Reason ?? "")));
        }
        var registro = (await J(await admin.GetAsync("/v1/admin/register?filter=curators"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("kind").GetString()).ToList();
        Assert.Contains("curator_invited", registro);
        Assert.Contains("invitation_accepted", registro);

        lista = await J(await admin.GetAsync("/v1/admin/curators"));
        var suoi = lista.GetProperty("curators").EnumerateArray().Where(x => x.GetProperty("email").GetString() == nuovo).ToList();
        Assert.Single(suoi);
        Assert.DoesNotContain(lista.GetProperty("invitations").EnumerateArray(), i => i.GetProperty("email").GetString() == nuovo);
        Assert.Contains(lista.GetProperty("languages").EnumerateArray(), l => l.GetProperty("code").GetString() == "sdc");

        var userId = suoi[0].GetProperty("userId").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/v1/admin/curators/{userId}/sdc/remove", new { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/v1/admin/curators/{userId}/sdc/remove", new { reason = "[ESEMPIO] lo ha chiesto" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/v1/review?language=sdc")).StatusCode);
    }

    [Fact]
    public async Task Un_invito_ritirato_o_scaduto_non_si_accetta()
    {
        var (admin, _, _) = await SignIn("adm", admin: true);
        var (c, _, email) = await SignIn("inv");
        await Invite(admin, email, "sdn");
        var ritirato = InvitationLink(email);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/v1/admin/invitations/{ritirato}/withdraw", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/v1/admin/invitations/{ritirato}/withdraw", new { })).StatusCode);
        var res = await Accept(c, ritirato);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("withdrawn", (await J(res)).GetProperty("error").GetString());

        await Invite(admin, email, "sdn");
        var scaduto = InvitationLink(email);
        await using (var db = _pg.NewDb())
            await db.CuratorInvitations.Where(i => i.Id == Guid.Parse(scaduto)).ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Equal("expired", (await J(await c.GetAsync($"/v1/invitations/{scaduto}"))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Accept(c, scaduto)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/v1/review?language=sdn")).StatusCode);
    }

    [Fact]
    public async Task Il_curatore_lascia_il_ruolo_e_chi_cancella_l_account_non_lascia_l_email_negli_inviti()
    {
        var (admin, _, _) = await SignIn("adm", admin: true);
        var (c, id, email) = await SignIn("via", curator: ["sdn"]);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync("/v1/me/curator/sdc")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/v1/me/curator/sdn")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/v1/review?language=sdn")).StatusCode);

        await Invite(admin, email, "sdn");
        var invito = Guid.Parse(InvitationLink(email));
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/v1/me")).StatusCode);
        await using var db = _pg.NewDb();
        var i = await db.CuratorInvitations.SingleAsync(x => x.Id == invito);
        Assert.NotNull(i.WithdrawnAt);
        Assert.EndsWith("@anonimo.invalid", i.Email);
        Assert.Contains(await db.StaffActions.Where(x => x.ActorId == id).ToListAsync(), x => x.Kind == StaffActionKinds.CuratorLeft);
    }

    [Fact]
    public async Task Sospendere_un_account_lo_fa_uscire_e_non_puo_rientrare_ne_sospendere_se_stessi()
    {
        var (admin, adminId, _) = await SignIn("adm", admin: true);
        var (vol, volId, email) = await SignIn("vol", nickname: "Da Sospendere");
        var cerca = await J(await admin.GetAsync("/v1/admin/users?q=Da%20Sospendere"));
        Assert.Contains(cerca.EnumerateArray(), u => u.GetProperty("email").GetString() == email);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/v1/admin/users/{adminId}/suspend", new { suspended = true, reason = "r" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/v1/admin/users/{Guid.NewGuid()}/suspend", new { suspended = true, reason = "r" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/v1/admin/users/{volId}/suspend", new { suspended = true, reason = "r" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await vol.GetAsync("/v1/me")).StatusCode);          // sessione chiusa subito

        var prima = _mail.Sent.Count;
        await NewClient().PostAsJsonAsync("/v1/auth/password/forgot", new { email });
        await _factory.PostaFatta();
        Assert.Equal(prima, _mail.Sent.Count);                                                        // nessun nuovo link

        await admin.PostAsJsonAsync($"/v1/admin/users/{volId}/suspend", new { suspended = false });
        var c = NewClient();
        await c.PostAsJsonAsync("/v1/auth/password/forgot", new { email });
        await _factory.PostaFatta();
        var reset = Accesso.TokenDi(_mail, email, "/entra/nuova-password/");
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync("/v1/auth/password/reset", new { token = reset, password = Accesso.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/login", new { identifier = email, password = Accesso.Password })).StatusCode);
    }

    [Fact]
    public async Task Il_primo_amministratore_si_crea_da_Admin_Email()
    {
        var email = $"primo.{Guid.NewGuid():N}@esempio.it";
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["Admin:Email"] = email.ToUpperInvariant() }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        f.CreateClient();                                                                              // avvia l'applicazione
        await using var db = _pg.NewDb();
        var u = await db.Users.SingleAsync(x => x.NormalizedEmail == email);
        Assert.True(u.IsAdmin);
        Assert.NotNull(u.EmailConfirmedAt);
        await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddDays(2), default);                     // la pulizia non lo cancella
        Assert.True(await db.Users.AnyAsync(x => x.NormalizedEmail == email));
    }

    // ---- il giro completo --------------------------------------------------------------------------------

    [Fact]
    public async Task Giro_completo_carica_propone_approva_e_la_frase_e_nel_catalogo()
    {
        await Load(U("Ciao {{name}}", 10, "HELLO"), U("Esci", 5, "LOGOUT"));
        var (vol, _, _) = await SignIn("vol", nickname: "Maria S.");
        var (cur, _, _) = await SignIn("cur", curator: ["sdc"]);
        var next = await J(await vol.GetAsync($"/v1/projects/{_slug}/next?language=sdc"));
        var unit = next.GetProperty("unit").GetProperty("id").GetString();
        var res = await vol.PostAsJsonAsync($"/v1/units/{unit}/proposals", new { language = "sdc", text = "[ESEMPIO] ciao {{name}}" });
        var pid = Guid.Parse((await J(res)).GetProperty("id").GetString()!);

        Assert.False((await Catalog()).GetProperty("entries").EnumerateObject().Any());               // in attesa: non è nel catalogo
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, pid)).StatusCode);
        var cat = await Catalog();
        Assert.Equal("[ESEMPIO] ciao {{name}}", cat.GetProperty("entries").GetProperty("x").GetProperty("HELLO").GetString());
        Assert.Equal(["Maria S."], cat.GetProperty("contributors").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Esci", (await J(await vol.GetAsync($"/v1/projects/{_slug}/next?language=sdc"))).GetProperty("unit").GetProperty("text").GetString());   // la frase approvata non si ripropone
    }

    // ---- correzioni dalla review ------------------------------------------------------------------------

    private async Task<Guid> Importata(string key)
    {
        var unit = await UnitIdByKey(key);
        var id = Guid.NewGuid();
        await using var db = _pg.NewDb();
        db.Proposals.Add(new Proposal { Id = id, UnitId = unit, LanguageCode = "sdc", Text = "[ESEMPIO] importata", Origin = ProposalOrigin.Import, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task Un_importata_in_attesa_non_e_fonte_scritta_e_chi_la_corregge_non_entra_nei_ringraziamenti()
    {
        await Load(U("Uno", 1, "A"));
        var (cur, _, _) = await SignIn("cur", nickname: "Curatore Imp", curator: ["sdc"]);
        var id = await Importata("A");
        var voce = (await J(await cur.GetAsync($"/v1/review/list?language=sdc&project={_slug}"))).GetProperty("items").EnumerateArray().Single();
        Assert.False(voce.GetProperty("fromSource").GetBoolean());
        Assert.Equal("l'app", voce.GetProperty("author").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, id, "[ESEMPIO] importata corretta")).StatusCode);
        Assert.Empty((await Catalog()).GetProperty("contributors").EnumerateArray());
    }

    [Fact]
    public async Task Un_invito_scaduto_resta_in_elenco_come_scaduto_e_si_rimanda()
    {
        var (admin, _, _) = await SignIn("adm", admin: true);
        var email = $"scade.{Guid.NewGuid():N}@esempio.it";
        await Invite(admin, email, "sdn");
        var id = Guid.Parse(InvitationLink(email));
        await using (var db = _pg.NewDb())
            await db.CuratorInvitations.Where(i => i.Id == id).ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        async Task<JsonElement> Mio() => (await J(await admin.GetAsync("/v1/admin/curators"))).GetProperty("invitations").EnumerateArray().Single(i => i.GetProperty("email").GetString() == email);
        Assert.True((await Mio()).GetProperty("expired").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await Invite(admin, email, "sdn")).StatusCode);
        Assert.False((await Mio()).GetProperty("expired").GetBoolean());
    }

    [Fact]
    public async Task Il_registro_non_si_modifica_non_si_svuota_e_ricorda_l_amministratore_che_se_ne_va()
    {
        var (admin, adminId, _) = await SignIn("adm", admin: true);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/v1/me")).StatusCode);
        await using var db = _pg.NewDb();
        Assert.Contains(await db.StaffActions.Where(x => x.ActorId == adminId).ToListAsync(), x => x.Kind == StaffActionKinds.AdminLeft);
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("TRUNCATE limbas.staff_actions"));
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM limbas.staff_actions"));
        Assert.True(await db.StaffActions.AnyAsync(x => x.ActorId == adminId));
    }
}
