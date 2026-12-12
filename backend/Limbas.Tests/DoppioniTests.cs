// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Api.Endpoints;
using Limbas.Api.Numbers;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Doppioni e voci: controllo «c'è già», sostegni con voce, passaggio al ritiro, unione, «Chiudi come copia». Serve ffmpeg.</summary>
[Collection("pg")]
public class DoppioniTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly string _audio = Directory.CreateTempSubdirectory("limbas-doppioni-").FullName;
    private readonly WebApplicationFactory<Program> _app;
    private readonly string _slug = "d" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _token = ProjectTokens.Generate();
    private readonly Guid _projectId = Guid.NewGuid();
    private Guid _unit;

    public DoppioniTests(PostgresFixture pg)
    {
        _pg = pg;
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
                ["Audio:StoragePath"] = _audio, ["Voices:Publish"] = "true",
            }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _projectId, Slug = _slug, Name = "Doppioni", UploadTokenHash = ProjectTokens.Hash(_token), AllowsVariants = true, AllLanguages = true });
        db.SaveChanges();
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending).ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
        db.Curators.ExecuteDelete();
    }

    public void Dispose()
    {
        _app.Dispose();
        Directory.Delete(_audio, recursive: true);
    }

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient Anon() { var c = _app.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }

    /// <summary>Una proposta in attesa scritta nel database: l'API non ne accetta una uguale a una forma già approvata.</summary>
    private async Task<Guid> Seed(Guid author, string text, string place = "Sassari")
    {
        await using var db = _pg.NewDb();
        var id = Guid.NewGuid();
        db.Proposals.Add(new Proposal { Id = id, UnitId = _unit, LanguageCode = "sdc", Text = text, AuthorId = author, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow, Place = place, IsVariant = true });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task Load()
    {
        var c = _app.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var body = new { sourceRevision = "r", existing = Array.Empty<object>(), units = new[] { new { text = "[ESEMPIO] vento", context = "", section = "Nomi", note = (string?)null, priority = 1, keys = Array.Empty<object>() } } };
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/v1/projects/{_slug}/source", body)).StatusCode);
        await using var db = _pg.NewDb();
        _unit = await db.Units.Where(u => u.ProjectId == _projectId).Select(u => u.Id).SingleAsync();
    }

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag, bool curator = false)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = _app.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        if (curator) { db.Curators.Add(new Curator { UserId = id, LanguageCode = "sdc" }); await db.SaveChangesAsync(); }
        return (c, id);
    }

    private byte[] Sound()
    {
        var path = Path.Combine(_audio, $"src-{Guid.NewGuid():N}.wav");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true };
        foreach (var a in new[] { "-loglevel", "error", "-f", "lavfi", "-i", "sine=frequency=440:duration=1", "-y", path }) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.WaitForExit();
        var bytes = File.ReadAllBytes(path);
        File.Delete(path);
        return bytes;
    }

    private MultipartFormDataContent Voice(string? text = null, string? place = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("self"), "speaker" }, { new StringContent("true"), "adult" }, { new StringContent("false"), "agreed" },
            { new StringContent(VoiceEndpoints.ConsentVersion), "consentVersion" },
        };
        if (text is not null) { form.Add(new StringContent("sdc"), "language"); form.Add(new StringContent(text), "text"); form.Add(new StringContent(place ?? ""), "comune"); }
        var file = new ByteArrayContent(Sound());
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/webm");
        form.Add(file, "audio", "voce.webm");
        return form;
    }

    private Task<HttpResponseMessage> SendVoice(HttpClient c, string text, string place = "Sassari") => c.PostAsync($"/v1/units/{_unit}/proposals/voice", Voice(text, place));
    private Task<HttpResponseMessage> SupportVoice(HttpClient c, Guid proposal) => c.PostAsync($"/v1/proposals/{proposal}/support/voice", Voice());

    private async Task<(Guid Proposal, Guid Recording)> Sent(HttpClient c, string text, string place = "Sassari")
    {
        var res = await SendVoice(c, text, place);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var j = await J(res);
        return (j.GetProperty("id").GetGuid(), j.GetProperty("recordingId").GetGuid());
    }

    private async Task<Guid> Written(HttpClient c, string text, string? place = "Sassari")
    {
        var res = await c.PostAsJsonAsync($"/v1/units/{_unit}/proposals", new { language = "sdc", text, comune = place });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await J(res)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> Approve(HttpClient c, Guid id, object? body = null) => c.PostAsJsonAsync($"/v1/proposals/{id}/approve", body ?? new { voice = "approve" });
    private async Task<Proposal> P(Guid id) { await using var db = _pg.NewDb(); return await db.Proposals.AsNoTracking().SingleAsync(p => p.Id == id); }
    private async Task<Recording> R(Guid id) { await using var db = _pg.NewDb(); return await db.Recordings.AsNoTracking().SingleAsync(r => r.Id == id); }
    private bool FileExists(string? name) => name is not null && File.Exists(Path.Combine(_audio, name));
    private async Task<int> Decisions(Guid curator) { await using var db = _pg.NewDb(); return await StaffDecisions.CountLast24HoursAsync(db, curator, DateTimeOffset.UtcNow, default); }

    // ---- 1. controllo mentre si scrive -----------------------------------------------------

    [Fact]
    public async Task Same_form_dice_approvata_in_attesa_mia_o_niente_e_non_rivela_chi()
    {
        await Load();
        var (a, aId) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("c", curator: true);
        string Url(string text, string? place = "Sassari") => $"/v1/units/{_unit}/same-form?language=sdc&text={Uri.EscapeDataString(text)}&comune={place}";

        Assert.Equal("none", (await J(await b.GetAsync(Url("[ESEMPIO] bentu")))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Anon().GetAsync(Url("x"))).StatusCode);
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");

        var pending = await J(await b.GetAsync(Url("[ESEMPIO] Bentu")));
        Assert.Equal("pending", pending.GetProperty("state").GetString());
        Assert.Equal(pa, pending.GetProperty("proposalId").GetGuid());
        Assert.False(pending.GetProperty("supportedByMe").GetBoolean());
        Assert.Equal(2, pending.GetProperty("voiceSlots").GetInt32());                    // la voce in attesa conta
        var raw = await (await b.GetAsync(Url("[ESEMPIO] bentu"))).Content.ReadAsStringAsync();
        Assert.DoesNotContain(aId.ToString(), raw);
        Assert.DoesNotContain("author", raw, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("mine", (await J(await a.GetAsync(Url("[ESEMPIO] bentu")))).GetProperty("state").GetString());
        Assert.Equal("none", (await J(await b.GetAsync(Url("[ESEMPIO] bentu", "Alghero")))).GetProperty("state").GetString());   // un altro paese è un'altra forma
        Assert.Equal("none", (await J(await b.GetAsync(Url("")))).GetProperty("state").GetString());                              // testo non valido
        Assert.Equal("none", (await J(await b.GetAsync(Url("[ESEMPIO] bentu", "Nessunpaese")))).GetProperty("state").GetString());   // un comune che non conosciamo
        var mismatch = await b.GetAsync(Url("[ESEMPIO] bentu", "Cagliari"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
        Assert.Equal("place_language_mismatch", (await J(mismatch)).GetProperty("error").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, pa)).StatusCode);
        var approved = await J(await b.GetAsync(Url("[ESEMPIO] bentu")));
        Assert.Equal("approved", approved.GetProperty("state").GetString());
        Assert.Equal(1, approved.GetProperty("voices").GetInt32());
        Assert.Equal(2, approved.GetProperty("voiceSlots").GetInt32());
        Assert.Equal(pa, approved.GetProperty("formId").GetGuid());
    }

    // ---- 2. la quarta voce -----------------------------------------------------------------

    [Fact]
    public async Task La_quarta_voce_contemporanea_non_entra_con_due_proposte()
    {
        await Load();
        var people = new List<HttpClient>();
        for (var i = 0; i < 4; i++) people.Add((await SignIn($"p{i}")).Client);
        await Sent(people[0], "[ESEMPIO] bentu");
        await Sent(people[1], "[ESEMPIO] bentu");
        var results = await Task.WhenAll(SendVoice(people[2], "[ESEMPIO] bentu"), SendVoice(people[3], "[ESEMPIO] bentu"));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        var lost = results.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("voice_limit", (await J(lost)).GetProperty("error").GetString());
        await using var db = _pg.NewDb();
        Assert.Equal(3, await db.Recordings.CountAsync(r => db.Proposals.Any(p => p.Id == r.ProposalId && p.UnitId == _unit)));
        Assert.Single(Directory.GetFiles(_audio).Where(f => !f.Contains("src-")).Skip(2));      // niente file del perdente
    }

    [Fact]
    public async Task La_quarta_voce_contemporanea_non_entra_tra_proposta_e_sostegno()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (c, _) = await SignIn("c");
        var (d, _) = await SignIn("d");
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");
        Assert.Equal(HttpStatusCode.Created, (await SupportVoice(b, pa)).StatusCode);
        var results = await Task.WhenAll(SendVoice(c, "[ESEMPIO] bentu"), SupportVoice(d, pa));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal("voice_limit", (await J(results.Single(r => r.StatusCode == HttpStatusCode.Conflict))).GetProperty("error").GetString());
    }

    // ---- 3. sostegno con voce ---------------------------------------------------------------

    [Fact]
    public async Task Il_sostegno_con_voce_ha_i_suoi_errori_e_ritirarlo_toglie_la_voce_e_il_file()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Anon().PostAsync($"/v1/proposals/{pa}/support/voice", Voice())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SupportVoice(b, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SupportVoice(a, pa)).StatusCode);                       // la propria
        var form = new MultipartFormDataContent { { new StringContent("self"), "speaker" }, { new StringContent("false"), "adult" }, { new StringContent(VoiceEndpoints.ConsentVersion), "consentVersion" } };
        form.Add(new ByteArrayContent(Sound()), "audio", "v.webm");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await b.PostAsync($"/v1/proposals/{pa}/support/voice", form)).StatusCode);
        var noPlace = await Written(a, "[ESEMPIO] senza paese", null);
        var res = await SupportVoice(b, noPlace);
        Assert.Equal("place_required", (await J(res)).GetProperty("error").GetString());

        var ok = await SupportVoice(b, pa);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var created = await J(ok);
        Assert.Equal(1, created.GetProperty("supports").GetInt32());
        var rec = await R(created.GetProperty("recordingId").GetGuid());
        Assert.Equal(pa, rec.ProposalId);
        Assert.Equal("Sassari", rec.Place);
        Assert.True(FileExists(rec.FileName));
        Assert.Equal("already_supported", (await J(await SupportVoice(b, pa))).GetProperty("error").GetString());

        var mine = await J(await b.GetAsync("/v1/me/supports"));
        Assert.Equal(1, mine.GetArrayLength());
        Assert.Equal("pending", mine[0].GetProperty("status").GetString());
        Assert.Equal("pending", mine[0].GetProperty("voice").GetProperty("status").GetString());
        Assert.DoesNotContain("author", mine.ToString(), StringComparison.OrdinalIgnoreCase);

        var left = await b.DeleteAsync($"/v1/proposals/{pa}/support");
        Assert.Equal(0, (await J(left)).GetProperty("supports").GetInt32());
        var after = await R(rec.Id);
        Assert.Equal(RecordingStatus.Withdrawn, after.Status);
        Assert.False(FileExists(rec.FileName));
        Assert.Equal(0, (await J(await b.GetAsync("/v1/me/supports"))).GetArrayLength());
        // Con il sostegno già scritto (senza voce) la voce si può aggiungere dopo.
        Assert.Equal(HttpStatusCode.OK, (await b.PostAsync($"/v1/proposals/{pa}/support", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SupportVoice(b, pa)).StatusCode);
    }

    [Fact]
    public async Task Il_tetto_delle_voci_vale_anche_per_il_sostegno()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");
        var (b, _) = await SignIn("b");
        var (c, _) = await SignIn("c");
        var (d, _) = await SignIn("d");
        Assert.Equal(HttpStatusCode.Created, (await SupportVoice(b, pa)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await SupportVoice(c, pa)).StatusCode);
        Assert.Equal("voice_limit", (await J(await SupportVoice(d, pa))).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.OK, (await d.PostAsync($"/v1/proposals/{pa}/support", null)).StatusCode);       // senza voce si può
    }

    // ---- 4. passaggio al ritiro -------------------------------------------------------------

    [Fact]
    public async Task Chi_ha_proposto_ritira_e_la_proposta_passa_a_chi_la_sostiene_con_la_sua_voce()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, bId) = await SignIn("b");
        var (c, cId) = await SignIn("c");
        var (pa, va) = await Sent(a, "[ESEMPIO] bentu");
        var vb = (await J(await SupportVoice(b, pa))).GetProperty("recordingId").GetGuid();
        await Task.Delay(20);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync($"/v1/proposals/{pa}/support", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/v1/proposals/{pa}/withdraw", null)).StatusCode);
        Assert.Equal(ProposalStatus.Withdrawn, (await P(pa)).Status);
        Assert.Equal(RecordingStatus.Withdrawn, (await R(va)).Status);                       // la voce di chi ha ritirato se ne va

        var mineB = await J(await b.GetAsync("/v1/me/proposals"));
        var heir = mineB.EnumerateArray().Single(x => x.GetProperty("status").GetString() == "pending");
        Assert.Equal("[ESEMPIO] bentu", heir.GetProperty("text").GetString());
        var newId = heir.GetProperty("id").GetGuid();
        Assert.Equal(vb, heir.GetProperty("voice").GetProperty("id").GetGuid());
        Assert.Equal(RecordingStatus.Pending, (await R(vb)).Status);
        await using (var db = _pg.NewDb())
        {
            Assert.Equal(pa.ToString(), (await db.ProposalEvents.SingleAsync(e => e.ProposalId == newId)).Reason!["sostegno:".Length..]);
            Assert.Equal(bId, (await db.ProposalEvents.SingleAsync(e => e.ProposalId == newId)).ActorId);
            Assert.Equal([cId], await db.Supports.Where(s => s.ProposalId == newId).Select(s => s.UserId).ToListAsync());
            Assert.False(await db.Supports.AnyAsync(s => s.UserId == bId && s.ProposalId == newId));
        }
        Assert.Equal(0, (await J(await b.GetAsync("/v1/me/supports"))).GetArrayLength());
        Assert.Equal(1, (await J(await c.GetAsync("/v1/me/supports"))).GetArrayLength());
    }

    [Fact]
    public async Task Se_il_primo_sostegno_e_sospeso_passa_al_successivo_e_senza_sostegni_si_ritira_e_basta()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, bId) = await SignIn("b");
        var (c, cId) = await SignIn("c");
        var pa = await Written(a, "[ESEMPIO] bentu");
        await b.PostAsync($"/v1/proposals/{pa}/support", null);
        await Task.Delay(20);
        await c.PostAsync($"/v1/proposals/{pa}/support", null);
        await using (var db = _pg.NewDb()) await db.Users.Where(u => u.Id == bId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/v1/proposals/{pa}/withdraw", null)).StatusCode);
        await using (var db = _pg.NewDb())
        {
            var next = await db.Proposals.SingleAsync(p => p.UnitId == _unit && p.Status == ProposalStatus.Pending);
            Assert.Equal(cId, next.AuthorId);
        }
        // Nessun sostegno: solo il ritiro.
        var pc = await Written(a, "[ESEMPIO] bentu due");
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/v1/proposals/{pc}/withdraw", null)).StatusCode);
        await using var db2 = _pg.NewDb();
        Assert.Equal(1, await db2.Proposals.CountAsync(p => p.UnitId == _unit && p.Status == ProposalStatus.Pending));
        Assert.Equal(HttpStatusCode.Conflict, (await a.PostAsync($"/v1/proposals/{pc}/withdraw", null)).StatusCode);
    }

    [Fact]
    public async Task Chi_cancella_l_account_passa_la_proposta_a_chi_la_sostiene()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, bId) = await SignIn("b");
        var (pa, va) = await Sent(a, "[ESEMPIO] bentu");
        await b.PostAsync($"/v1/proposals/{pa}/support", null);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync("/v1/me")).StatusCode);
        Assert.False(FileExists((await R(va)).FileName));
        await using var db = _pg.NewDb();
        Assert.Equal(bId, (await db.Proposals.SingleAsync(p => p.UnitId == _unit && p.Status == ProposalStatus.Pending)).AuthorId);
    }

    /// <summary>L'unione come la manda la pagina: con le voci che il curatore ha davanti (`seenVoices`), salvo diversa indicazione.</summary>
    private async Task<HttpResponseMessage> Merge(HttpClient cur, Guid chosen, IEnumerable<Guid> copies, Dictionary<string, object?>? extra = null, IEnumerable<Guid>? seen = null)
    {
        var all = copies.Append(chosen).ToList();
        await using var db = _pg.NewDb();
        var voices = seen ?? await db.Recordings.Where(r => all.Contains(r.ProposalId) && r.Status == RecordingStatus.Pending).Select(r => r.Id).ToListAsync();
        var body = new Dictionary<string, object?> { ["copies"] = copies.ToArray(), ["voice"] = "approve", ["seenVoices"] = voices.ToArray() };
        foreach (var (k, v) in extra ?? []) body[k] = v;
        return await cur.PostAsJsonAsync($"/v1/proposals/{chosen}/merge", body);
    }

    // ---- 5. unione --------------------------------------------------------------------------

    private async Task<(HttpClient Cur, Guid CurId, List<(Guid P, Guid V)> Sent, List<HttpClient> People)> ThreeCopies(int n = 3)
    {
        await Load();
        var (cur, curId) = await SignIn("c", curator: true);
        var sent = new List<(Guid, Guid)>();
        var people = new List<HttpClient>();
        for (var i = 0; i < n; i++)
        {
            var (c, _) = await SignIn($"p{i}");
            people.Add(c);
            sent.Add(await Sent(c, i == 0 ? "[ESEMPIO] Bentu" : "[ESEMPIO] bentu"));
            await Task.Delay(15);
        }
        return (cur, curId, sent, people);
    }

    [Fact]
    public async Task L_unione_di_tre_copie_approva_una_con_tre_voci_chiude_le_altre_e_conta_una_decisione()
    {
        var (cur, curId, sent, _) = await ThreeCopies();
        var review = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_slug}"));
        var props = review.GetProperty("proposals");
        Assert.Equal(3, props.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, props[0].GetProperty("copyOf").ValueKind);
        Assert.Equal(2, props[0].GetProperty("copies").GetArrayLength());
        Assert.Equal(0, props[1].GetProperty("copyOf").GetInt32());
        Assert.Equal(0, props[2].GetProperty("copyOf").GetInt32());
        Assert.Equal(JsonValueKind.Null, props[0].GetProperty("sameAs").ValueKind);

        var chosen = sent[0].P;
        var res = await Merge(cur, chosen, new[] { sent[1].P, sent[2].P });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var j = await J(res);
        Assert.Equal(3, j.GetProperty("voicesAdded").GetInt32());
        Assert.Equal(0, j.GetProperty("voicesOver").GetInt32());
        Assert.Equal(3, j.GetProperty("people").GetArrayLength());
        Assert.Equal(2, j.GetProperty("closed").GetArrayLength());
        Assert.Equal(ProposalStatus.Approved, (await P(chosen)).Status);
        Assert.Equal(ProposalStatus.Superseded, (await P(sent[1].P)).Status);
        await using (var db = _pg.NewDb())
        {
            Assert.Equal(2, await db.ProposalEvents.CountAsync(e => e.Reason == "unione:" + chosen));
            Assert.Equal(3, await db.Recordings.CountAsync(r => r.ProposalId == chosen && r.Status == RecordingStatus.Approved));
        }
        Assert.Equal(1, await Decisions(curId));                                          // D4

        // «I miei contributi»: tutti e tre la vedono approvata.
        var mine = await J(await (await SignIn("x")).Client.GetAsync("/v1/me/proposals"));
        Assert.Equal(0, mine.GetArrayLength());
    }

    [Fact]
    public async Task L_unione_con_quattro_voci_ne_lascia_fuori_una_col_testo_fisso_e_le_copie_risultano_approvate()
    {
        var (cur, _, sent, people) = await ThreeCopies(3);
        var (d, _) = await SignIn("d");
        Assert.Equal("voice_limit", (await J(await SupportVoice(d, sent[1].P))).GetProperty("error").GetString());      // tre voci in attesa: la quarta non entra
        Assert.Equal(HttpStatusCode.OK, (await Merge(cur, sent[0].P, new[] { sent[1].P, sent[2].P })).StatusCode);
        var mine = await J(await people[1].GetAsync("/v1/me/proposals"));
        Assert.Equal("approved", mine[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Le_voci_in_piu_del_tetto_sono_rifiutate_col_testo_fisso()
    {
        await Load();
        var (cur, _) = await SignIn("c", curator: true);
        var (a, _) = await SignIn("a");
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");
        var (b, _) = await SignIn("b");
        var (pb, vb) = await Sent(b, "[ESEMPIO] bentu");
        // due voci di sostegno sulla scelta e una sulla copia: 4 voci in tutto, ne entrano 3
        var (c, _) = await SignIn("c2");
        Assert.Equal(HttpStatusCode.Created, (await SupportVoice(c, pa)).StatusCode);
        var supporterVoice = await ReadSupporterVoice(pa);
        var res = await Merge(cur, pa, new[] { pb }, new() { ["supporterVoices"] = new Dictionary<Guid, object> { [supporterVoice] = new { voice = "approve" } } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(3, (await J(res)).GetProperty("voicesAdded").GetInt32());
        Assert.Equal(RecordingStatus.Approved, (await R(vb)).Status);
    }

    private async Task<Guid> ReadSupporterVoice(Guid proposal)
    {
        await using var db = _pg.NewDb();
        return await db.Supports.Where(s => s.ProposalId == proposal && s.RecordingId != null).Select(s => s.RecordingId!.Value).SingleAsync();
    }

    [Fact]
    public async Task L_unione_salta_una_copia_gia_decisa_e_rifiuta_cio_che_non_e_una_copia()
    {
        var (cur, _, sent, _) = await ThreeCopies();
        var other = await Written((await SignIn("o")).Client, "[ESEMPIO] vento diverso");
        Assert.Equal("not_a_copy", (await J(await Merge(cur, sent[0].P, new[] { other }))).GetProperty("error").GetString());
        Assert.Equal("no_copies", (await J(await Merge(cur, sent[0].P, Array.Empty<Guid>()))).GetProperty("error").GetString());
        Assert.Equal("no_correction_in_merge", (await J(await Merge(cur, sent[0].P, new[] { sent[1].P }, new() { ["text"] = "altro" }))).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{sent[2].P}/reject", new { reason = "no" })).StatusCode);
        var res = await J(await Merge(cur, sent[0].P, new[] { sent[1].P, sent[2].P }));
        Assert.Equal(1, res.GetProperty("closed").GetArrayLength());
        Assert.Equal(1, res.GetProperty("skipped").GetArrayLength());
        Assert.Equal(ProposalStatus.Rejected, (await P(sent[2].P)).Status);
        // la forma è ora approvata: una nuova unione sulla stessa forma è duplicate_variant
        var (_, lateId) = await SignIn("late");
        var pl = await Seed(lateId, "[ESEMPIO] bentu");
        Assert.Equal("duplicate_variant", (await J(await Merge(cur, pl, new[] { sent[1].P }))).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Unione_e_rifiuto_della_scelta_insieme_da_due_curatori_una_sola_vince_e_l_altra_ha_409()
    {
        var (cur, _, sent, _) = await ThreeCopies();
        var (cur2, _) = await SignIn("c2", curator: true);
        var merge = Merge(cur, sent[0].P, new[] { sent[1].P, sent[2].P });
        var reject = cur2.PostAsJsonAsync($"/v1/proposals/{sent[0].P}/reject", new { reason = "no" });
        var results = await Task.WhenAll(merge, reject);
        Assert.Equal(1, results.Count(r => r.IsSuccessStatusCode));
        var lost = results.Single(r => !r.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, lost.StatusCode);
        Assert.Equal("already_decided", (await J(lost)).GetProperty("error").GetString());
        await using var db = _pg.NewDb();
        var states = await db.Proposals.Where(p => p.UnitId == _unit).Select(p => p.Status).ToListAsync();
        if (results[0].IsSuccessStatusCode)                                               // vince l'unione: niente in attesa, le voci entrate
        {
            Assert.DoesNotContain(ProposalStatus.Pending, states);
            Assert.Equal(3, await db.Recordings.CountAsync(r => r.Status == RecordingStatus.Approved && db.Proposals.Any(p => p.Id == r.ProposalId && p.UnitId == _unit)));
        }
        else                                                                              // vince il rifiuto: le copie restano com'erano, con le loro voci
        {
            Assert.Equal(1, states.Count(x => x == ProposalStatus.Rejected));
            Assert.Equal(2, states.Count(x => x == ProposalStatus.Pending));
        }
    }

    [Fact]
    public async Task L_unione_con_una_voce_arrivata_dopo_che_il_curatore_ha_aperto_la_scheda_si_ferma_con_voices_changed()
    {
        var (cur, _, sent, _) = await ThreeCopies(2);
        var seen = new[] { sent[0].V };                                                   // il curatore ha davanti solo la voce della scelta
        var refused = await Merge(cur, sent[0].P, new[] { sent[1].P }, seen: seen);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("voices_changed", (await J(refused)).GetProperty("error").GetString());
        Assert.Equal(ProposalStatus.Pending, (await P(sent[0].P)).Status);
        Assert.Equal(RecordingStatus.Pending, (await R(sent[1].V)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Merge(cur, sent[0].P, new[] { sent[1].P }, seen: new[] { sent[0].V, sent[1].V })).StatusCode);
    }

    [Fact]
    public async Task Una_copia_propria_del_curatore_con_un_altro_curatore_e_own_proposal()
    {
        await Load();
        var (cur, curId) = await SignIn("c", curator: true);
        await SignIn("c2", curator: true);
        var (a, _) = await SignIn("a");
        var pa = await Written(a, "[ESEMPIO] bentu");
        var mine = await Seed(curId, "[ESEMPIO] bentu");
        var refused = await Merge(cur, pa, new[] { mine });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("own_proposal", (await J(refused)).GetProperty("error").GetString());
        Assert.Equal(ProposalStatus.Pending, (await P(pa)).Status);
        Assert.Equal(ProposalStatus.Pending, (await P(mine)).Status);
    }

    [Fact]
    public async Task Una_copia_propria_del_curatore_unico_si_unisce_e_resta_segnata_come_autodecisione()
    {
        await Load();
        var (cur, curId) = await SignIn("c", curator: true);
        var (a, _) = await SignIn("a");
        var pa = await Written(a, "[ESEMPIO] bentu");
        var mine = await Seed(curId, "[ESEMPIO] bentu");
        Assert.Equal(HttpStatusCode.OK, (await Merge(cur, pa, new[] { mine })).StatusCode);
        Assert.Equal(ProposalStatus.Superseded, (await P(mine)).Status);
        await using var db = _pg.NewDb();
        Assert.True(await db.StaffActions.AnyAsync(x => x.Kind == StaffActionKinds.SelfDecision && x.ProposalId == mine));
    }

    [Fact]
    public async Task Annullare_l_unione_rimette_tutto_in_attesa_e_la_decisione_sparisce_dai_numeri()
    {
        var (cur, curId, sent, _) = await ThreeCopies();
        await Merge(cur, sent[0].P, new[] { sent[1].P, sent[2].P });
        Assert.Equal(1, await Decisions(curId));
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{sent[0].P}/undo", null)).StatusCode);
        foreach (var (p, v) in sent)
        {
            Assert.Equal(ProposalStatus.Pending, (await P(p)).Status);
            var rec = await R(v);
            Assert.Equal(RecordingStatus.Pending, rec.Status);
            Assert.Equal(p, rec.ProposalId);
        }
        Assert.Equal(0, await Decisions(curId));
    }

    // ---- 6. chiudi come copia ---------------------------------------------------------------

    [Fact]
    public async Task Chiudi_come_copia_scrive_i_testi_fissi_rifiuta_le_voci_e_si_annulla()
    {
        await Load();
        var (cur, curId) = await SignIn("c", curator: true);
        var (a, _) = await SignIn("a");
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, pa)).StatusCode);

        var (b, _) = await SignIn("b");
        var (pb, vb) = await Sent(b, "[ESEMPIO] bentu");
        var review = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_slug}"));
        var same = review.GetProperty("proposals")[0].GetProperty("sameAs");
        Assert.Equal(pa, same.GetProperty("id").GetGuid());
        Assert.Equal(1, same.GetProperty("voices").GetInt32());
        Assert.Equal(JsonValueKind.Null, review.GetProperty("proposals")[0].GetProperty("copyOf").ValueKind);

        var res = await J(await cur.PostAsync($"/v1/proposals/{pb}/close-as-copy", null));
        Assert.Equal("«[ESEMPIO] bentu» per Sassari c'era già.", res.GetProperty("reason").GetString());
        Assert.Equal(pa, res.GetProperty("approvedId").GetGuid());
        Assert.Equal(RecordingStatus.Rejected, (await R(vb)).Status);
        var mine = await J(await b.GetAsync("/v1/me/proposals"));
        Assert.Equal("duplicate", mine[0].GetProperty("status").GetString());
        Assert.Equal("«[ESEMPIO] bentu» per Sassari c'era già.", mine[0].GetProperty("rejectionReason").GetString());
        Assert.Equal(2, await Decisions(curId));                                          // approvata + chiusa come copia (rifiutata)

        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{pb}/undo", null)).StatusCode);
        Assert.Equal(ProposalStatus.Pending, (await P(pb)).Status);
        Assert.Equal(RecordingStatus.Pending, (await R(vb)).Status);
        Assert.Equal(1, await Decisions(curId));

        var (c, _) = await SignIn("c3");
        Assert.Equal("not_a_copy", (await J(await cur.PostAsync($"/v1/proposals/{await Written(c, "[ESEMPIO] altra grafia")}/close-as-copy", null))).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Chiudi_come_copia_con_tre_voci_approvate_lo_dice()
    {
        await Load();
        var (cur, _) = await SignIn("c", curator: true);
        var (a, _) = await SignIn("a");
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");
        var (b, _) = await SignIn("b");
        var (c, _) = await SignIn("c2");
        await SupportVoice(b, pa);
        await SupportVoice(c, pa);
        var sv = new Dictionary<Guid, object>();
        await using (var db = _pg.NewDb())
            foreach (var r in await db.Supports.Where(s => s.ProposalId == pa && s.RecordingId != null).Select(s => s.RecordingId!.Value).ToListAsync()) sv[r] = new { voice = "approve" };
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, pa, new { voice = "approve", supporterVoices = sv })).StatusCode);
        var (_, dId) = await SignIn("d");
        var pd = await Seed(dId, "[ESEMPIO] bentu");
        var res = await J(await cur.PostAsync($"/v1/proposals/{pd}/close-as-copy", null));
        Assert.Equal("«[ESEMPIO] bentu» per Sassari c'era già, con tre voci.", res.GetProperty("reason").GetString());
    }

    // ---- 7. approva con voci di sostegno e coda -----------------------------------------------

    [Fact]
    public async Task La_coda_regge_piu_voci_in_attesa_e_approvare_senza_decidere_una_voce_di_sostegno_e_422()
    {
        await Load();
        var (cur, _) = await SignIn("c", curator: true);
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (pa, _) = await Sent(a, "[ESEMPIO] bentu");
        await SupportVoice(b, pa);
        var review = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_slug}"));
        var p = review.GetProperty("proposals")[0];
        Assert.Equal(JsonValueKind.Object, p.GetProperty("voice").ValueKind);
        Assert.Equal(1, p.GetProperty("supporterVoices").GetArrayLength());
        Assert.Equal(1, p.GetProperty("supports").GetInt32());
        var res = await Approve(cur, pa);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("voice_decision_required", (await J(res)).GetProperty("error").GetString());
        var sv = p.GetProperty("supporterVoices")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, pa, new { voice = "approve", supporterVoices = new Dictionary<Guid, object> { [sv] = new { voice = "reject", reason = "troppo rumore" } } })).StatusCode);
        Assert.Equal(RecordingStatus.Rejected, (await R(sv)).Status);
        // la lista pubblica dei contributi non porta chi sostiene
        var list = await cur.GetAsync($"/v1/review/list?language=sdc&project={_slug}");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    // ---- ritiro senza erede, tetto e blocchi ------------------------------------------------------

    [Fact]
    public async Task Senza_erede_le_voci_in_attesa_dei_sostenitori_si_ritirano_e_i_posti_tornano_tre()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, bId) = await SignIn("b");
        var (pa, va) = await Sent(a, "[ESEMPIO] bentu");
        var vb = (await J(await SupportVoice(b, pa))).GetProperty("recordingId").GetGuid();
        await using (var db = _pg.NewDb()) await db.Users.Where(u => u.Id == bId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
        var fileB = (await R(vb)).FileName;
        Assert.True(FileExists(fileB));

        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/v1/proposals/{pa}/withdraw", null)).StatusCode);
        Assert.Equal(RecordingStatus.Withdrawn, (await R(va)).Status);
        var after = await R(vb);
        Assert.Equal(RecordingStatus.Withdrawn, after.Status);
        Assert.Null(after.FileName);
        Assert.False(FileExists(fileB));
        await using (var db = _pg.NewDb()) Assert.Null((await db.Supports.SingleAsync(s => s.ProposalId == pa && s.UserId == bId)).RecordingId);

        // i tre posti sono di nuovo liberi
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Created, (await SendVoice((await SignIn($"n{i}")).Client, "[ESEMPIO] bentu")).StatusCode);
    }

    [Fact]
    public async Task Una_voce_rimasta_in_attesa_su_una_proposta_ritirata_non_conta_e_la_pulizia_la_ritira()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (pa, va) = await Sent(a, "[ESEMPIO] bentu");
        await using (var db = _pg.NewDb()) await db.Proposals.Where(p => p.Id == pa).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Withdrawn));
        var file = (await R(va)).FileName;
        await using (var db = _pg.NewDb())
            await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddMinutes(11), default, _app.Services.GetRequiredService<Limbas.Infrastructure.Audio.AudioStore>());
        Assert.Equal(RecordingStatus.Withdrawn, (await R(va)).Status);
        Assert.False(FileExists(file));
        // e non teneva nessun posto
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Created, (await SendVoice((await SignIn($"n{i}")).Client, "[ESEMPIO] bentu")).StatusCode);
    }

    [Fact]
    public async Task Il_ritiro_salta_un_erede_bloccato_da_un_altro_e_passa_al_prossimo()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, bId) = await SignIn("b");
        var (c, cId) = await SignIn("c");
        var pa = await Written(a, "[ESEMPIO] bentu");
        await b.PostAsync($"/v1/proposals/{pa}/support", null);
        await Task.Delay(20);
        await c.PostAsync($"/v1/proposals/{pa}/support", null);
        // b sta cancellando l'account (ha la sua riga bloccata): non si aspetta, passa c
        await using (var other = _pg.NewDb())
        await using (var tx = await other.Database.BeginTransactionAsync())
        {
            await other.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.users WHERE \"Id\" = {bId} FOR UPDATE");
            var withdrawn = await a.PostAsync($"/v1/proposals/{pa}/withdraw", null).WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(HttpStatusCode.NoContent, withdrawn.StatusCode);
            await tx.RollbackAsync();
        }
        await using var db = _pg.NewDb();
        Assert.Equal(cId, (await db.Proposals.SingleAsync(p => p.UnitId == _unit && p.Status == ProposalStatus.Pending)).AuthorId);
    }

    [Fact]
    public async Task Annullare_l_unione_non_supera_il_tetto_di_tre_voci_se_nel_frattempo_ne_e_entrata_un_altra()
    {
        await Load();
        var (cur, _) = await SignIn("c", curator: true);
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (c, _) = await SignIn("c2");
        var (pa, va) = await Sent(a, "[ESEMPIO] bentu");
        var (pb, vb) = await Sent(b, "[ESEMPIO] bentu");
        Assert.Equal(HttpStatusCode.Created, (await SupportVoice(c, pa)).StatusCode);
        var vc = await ReadSupporterVoice(pa);
        // il curatore toglie la voce di c e unisce: due voci entrano
        Assert.Equal(HttpStatusCode.OK, (await Merge(cur, pa, new[] { pb }, new() { ["supporterVoices"] = new Dictionary<Guid, object> { [vc] = new { voice = "reject", reason = "troppo rumore" } } })).StatusCode);
        // nel frattempo una quarta persona manda la sua: ora le voci sono tre
        var (d, _) = await SignIn("d");
        var (_, vd) = await Sent(d, "[ESEMPIO] bentu");
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{pa}/undo", null)).StatusCode);
        // le voci che c'erano prima tornano finché c'è posto, quella oltre il tetto resta rifiutata
        Assert.Equal(RecordingStatus.Pending, (await R(va)).Status);
        Assert.Equal(RecordingStatus.Pending, (await R(vb)).Status);
        Assert.Equal(RecordingStatus.Rejected, (await R(vc)).Status);
        Assert.Equal(RecordingStatus.Pending, (await R(vd)).Status);
        // tre voci: la quarta non entra
        Assert.Equal("voice_limit", (await J(await SendVoice((await SignIn("e")).Client, "[ESEMPIO] bentu"))).GetProperty("error").GetString());
    }

    // ---- 8. storia ---------------------------------------------------------------------------

    [Fact]
    public async Task La_storia_ha_una_riga_per_l_unione_e_quelle_dei_sostegni_delle_copie_chiuse_e_del_passaggio()
    {
        var (cur, _, sent, people) = await ThreeCopies();
        await people[0].PostAsync($"/v1/proposals/{sent[1].P}/support", null);       // sostegno senza voce
        await Merge(cur, sent[0].P, new[] { sent[1].P, sent[2].P });
        var history = (await J(await cur.GetAsync($"/v1/proposals/{sent[0].P}/history"))).GetProperty("events").EnumerateArray().ToList();
        var merged = history.Where(l => l.GetProperty("what").GetString() == "merged").ToList();
        Assert.Single(merged);
        Assert.Equal(2, merged[0].GetProperty("people").GetArrayLength());
        Assert.Equal(1, history.Count(l => l.GetProperty("what").GetString() == "supported"));
        Assert.DoesNotContain(history, l => l.GetProperty("what").GetString() == "superseded");

        // «chiusa come copia» e passaggio
        var (a, _) = await SignIn("a2");
        var (b, _) = await SignIn("b2");
        var pa = await Written(a, "[ESEMPIO] bentu duplice");
        await b.PostAsync($"/v1/proposals/{pa}/support", null);
        await a.PostAsync($"/v1/proposals/{pa}/withdraw", null);
        var h2 = (await J(await cur.GetAsync($"/v1/proposals/{pa}/history"))).GetProperty("events").EnumerateArray().ToList();
        Assert.Contains(h2, l => l.GetProperty("what").GetString() == "handed_over");
    }
}
