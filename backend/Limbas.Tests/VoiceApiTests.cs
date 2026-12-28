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
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Voci, loro revisione, segnalazioni e rimozioni. Serve ffmpeg sulla macchina (come nel contenitore dell'API).</summary>
[Collection("pg")]
public class VoiceApiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly string _audio = Directory.CreateTempSubdirectory("limbas-voci-").FullName;
    private readonly WebApplicationFactory<Program> _on, _off;
    private readonly string _slug = "a" + Guid.NewGuid().ToString("N")[..10];
    private readonly string _token = ProjectTokens.Generate();
    private readonly Guid _projectId = Guid.NewGuid();
    private Guid _unit;

    public VoiceApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _on = Factory(publish: true);
        _off = Factory(publish: false);
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _projectId, Slug = _slug, Name = "Voci", UploadTokenHash = ProjectTokens.Hash(_token), AllowsVariants = true, AllLanguages = true });
        db.SaveChanges();
        db.Proposals.Where(x => x.Status == ProposalStatus.Pending).ExecuteUpdate(u => u.SetProperty(x => x.Status, ProposalStatus.Withdrawn));
        db.Curators.ExecuteDelete();
    }

    private WebApplicationFactory<Program> Factory(bool publish) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
            ["Audio:StoragePath"] = _audio, ["Voices:Publish"] = publish ? "true" : "false",
        }));
        b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
    });

    public void Dispose()
    {
        // La parola messa nell'archivio vero si toglie: il database è condiviso con le prove del caricamento.
        if (_word.Length > 0)
        {
            using var db = _pg.NewDb();
            var forms = db.Proposals.Where(p => p.UnitId == _unit).Select(p => p.Id);
            db.Reports.Where(r => forms.Contains(r.ProposalId)).ExecuteDelete();
            db.Recordings.Where(r => forms.Contains(r.ProposalId) || forms.Contains(r.SubmittedProposalId)).ExecuteDelete();
            db.ProposalEvents.Where(e => forms.Contains(e.ProposalId)).ExecuteDelete();
            db.Proposals.Where(p => p.UnitId == _unit).ExecuteDelete();
            db.Units.Where(u => u.Id == _unit).ExecuteDelete();
        }
        _on.Dispose();
        _off.Dispose();
        Directory.Delete(_audio, recursive: true);
    }

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient NewClient(WebApplicationFactory<Program>? f = null) { var c = (f ?? _on).CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task Load()
    {
        var c = _on.CreateClient();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var body = new { sourceRevision = "r", existing = Array.Empty<object>(), units = new[] { new { text = "[ESEMPIO] parola", context = "", section = "Nomi", note = (string?)null, priority = 1, keys = Array.Empty<object>() } } };
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/v1/projects/{_slug}/source", body)).StatusCode);
        await using var db = _pg.NewDb();
        _unit = await db.Units.Where(u => u.ProjectId == _projectId).Select(u => u.Id).SingleAsync();
    }

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag, string[]? curator = null, bool admin = false)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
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

    private Task<HttpResponseMessage> Send(HttpClient c, string text = "[ESEMPIO] forma", string? place = "Sassari", byte[]? audio = null,
        string speaker = "self", bool adult = true, bool agreed = false, string version = VoiceEndpoints.ConsentVersion)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("sdc"), "language" }, { new StringContent(text), "text" }, { new StringContent(place ?? ""), "comune" },
            { new StringContent(speaker), "speaker" }, { new StringContent(adult ? "true" : "false"), "adult" },
            { new StringContent(agreed ? "true" : "false"), "agreed" }, { new StringContent(version), "consentVersion" },
        };
        var file = new ByteArrayContent(audio ?? Sound());
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/webm");   // il server non se ne fida
        form.Add(file, "audio", "voce.webm");
        return c.PostAsync($"/v1/units/{_unit}/proposals/voice", form);
    }

    private async Task<(Guid Proposal, Guid Recording)> Sent(HttpClient c, string text = "[ESEMPIO] forma", string place = "Sassari")
    {
        var res = await Send(c, text, place);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var j = await J(res);
        return (j.GetProperty("id").GetGuid(), j.GetProperty("recordingId").GetGuid());
    }

    private static Task<HttpResponseMessage> Approve(HttpClient c, Guid id, object? body = null) => c.PostAsJsonAsync($"/v1/proposals/{id}/approve", body ?? new { voice = "approve" });
    private static Task<HttpResponseMessage> Listen(HttpClient c, Guid recording) => c.GetAsync($"/v1/voices/{recording}/audio");
    private async Task<Recording> Row(Guid id) { await using var db = _pg.NewDb(); return await db.Recordings.SingleAsync(r => r.Id == id); }
    private async Task<ProposalStatus> Status(Guid id) { await using var db = _pg.NewDb(); return (await db.Proposals.SingleAsync(p => p.Id == id)).Status; }
    private bool FileExists(string? name) => name is not null && File.Exists(Path.Combine(_audio, name));
    private async Task<List<JsonElement>> PublicForms(WebApplicationFactory<Program>? f = null)
    {
        var j = await J(await (f ?? _on).CreateClient().GetAsync("/v1/word?it=" + Uri.EscapeDataString(_word)));
        return j.GetProperty("results")[0].GetProperty("forms").EnumerateArray().ToList();
    }
    private string _word = "";

    /// <summary>Per le pagine pubbliche serve una parola nell'archivio vero.</summary>
    private async Task LoadArchive()
    {
        _word = "prova" + Guid.NewGuid().ToString("N")[..8];
        await using var db = _pg.NewDb();
        var archive = await db.Projects.Where(p => p.Slug == "archivio").Select(p => p.Id).SingleAsync();
        _unit = Guid.NewGuid();
        db.Units.Add(new Unit { Id = _unit, ProjectId = archive, Text = _word, Context = "nome m" });
        await db.SaveChangesAsync();
    }

    // ---- mandare -------------------------------------------------------------------------

    [Fact]
    public async Task Per_mandare_una_voce_servono_accesso_paese_consenso_e_un_audio_vero_e_corto()
    {
        await Load();
        var (a, _) = await SignIn("a");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(NewClient())).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(a, place: null)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(a, place: "Paese che non c'è")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(a, text: "")).StatusCode);                       // la voce da sola no
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(a, adult: false)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(a, speaker: "other")).StatusCode);               // manca il «è d'accordo»
        Assert.Equal(HttpStatusCode.Conflict, (await Send(a, version: "vecchia")).StatusCode);

        async Task<string?> Why(byte[] audio)
        {
            var res = await Send(a, audio: audio);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            return (await J(res)).GetProperty("reason").GetString();
        }
        Assert.Equal("unsupported_type", await Why("<!doctype html><script>alert(1)</script>"u8.ToArray()));
        Assert.Equal("unsupported_type", await Why("#EXTM3U\nfile:///etc/passwd\n"u8.ToArray()));
        Assert.Equal("unreadable", await Why([0x1A, 0x45, 0xDF, 0xA3, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]));
        Assert.Equal("too_long", await Why(Sound(17)));
        Assert.Equal("too_short", await Why(Sound(0.05)));
        Assert.Equal("too_big", await Why(new byte[AudioConverter.MaxBytes + 1]));
        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.Proposals.CountAsync(p => p.UnitId == _unit));                                        // niente resta a metà
        Assert.Empty(Directory.GetFiles(_audio));
    }

    [Theory]
    [InlineData("webm", "libopus")]
    [InlineData("m4a", "aac")]
    [InlineData("ogg", "libopus")]
    [InlineData("wav", "pcm_s16le")]
    public async Task Ciò_che_registrano_i_browser_diventa_MP3_senza_metadati(string extension, string codec)
    {
        await Load();
        var (a, _) = await SignIn("a");
        var res = await Send(a, audio: Sound(2, extension, ["-c:a", codec]), speaker: "other", agreed: true);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var row = await Row((await J(res)).GetProperty("recordingId").GetGuid());
        Assert.True(row.OtherSpeaker);
        Assert.InRange(row.DurationMs, 1800, 2300);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(_audio, row.FileName!));
        Assert.EndsWith(".mp3", row.FileName);
        Assert.DoesNotContain("SEGRETO", System.Text.Encoding.Latin1.GetString(bytes));
    }

    [Fact]
    public async Task Al_massimo_tre_voci_per_forma_e_paese()
    {
        await Load();
        var people = new List<HttpClient>();
        for (var i = 0; i < 4; i++) people.Add((await SignIn("p" + i)).Client);
        for (var i = 0; i < 3; i++) await Sent(people[i]);
        var res = await Send(people[3]);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("voice_limit", (await J(res)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Created, (await Send(people[3], place: "Sorso")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(people[0])).StatusCode);                                    // la stessa persona non la rimanda
    }

    // ---- ascoltare -----------------------------------------------------------------------

    [Fact]
    public async Task Una_voce_in_attesa_la_sentono_solo_autore_curatore_e_amministratore_e_il_primo_ascolto_resta_nel_registro()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (altro, _) = await SignIn("altro");
        var (cur, curId) = await SignIn("cur", curator: ["sdc"]);
        var (src, _) = await SignIn("src", curator: ["src"]);
        var (adm, _) = await SignIn("adm", admin: true);
        var (_, voice) = await Sent(a);
        foreach (var c in new[] { NewClient(), altro, src }) Assert.Equal(HttpStatusCode.NotFound, (await Listen(c, voice)).StatusCode);
        var res = await Listen(a, voice);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("audio/mpeg", res.Content.Headers.ContentType!.MediaType);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await Listen(cur, voice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Listen(cur, voice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Listen(adm, voice)).StatusCode);
        var range = new HttpRequestMessage(HttpMethod.Get, $"/v1/voices/{voice}/audio");
        range.Headers.Range = new RangeHeaderValue(0, 1);
        Assert.Equal(HttpStatusCode.PartialContent, (await cur.SendAsync(range)).StatusCode);                          // Safari chiede i pezzi
        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.StaffActions.CountAsync(x => x.RecordingId == voice && x.ActorId == curId && x.Kind == StaffActionKinds.VoiceListened));
    }

    [Fact]
    public async Task Le_voci_approvate_sono_pubbliche_solo_se_la_pubblicazione_e_accesa()
    {
        await LoadArchive();
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p, voice) = await Sent(a);
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p)).StatusCode);

        var on = Assert.Single(await PublicForms());
        Assert.Equal(voice, Assert.Single(on.GetProperty("voices").EnumerateArray()).GetProperty("id").GetGuid());
        var free = await Listen(NewClient(), voice);
        Assert.Equal(HttpStatusCode.OK, free.StatusCode);
        Assert.Contains("public", free.Headers.CacheControl!.ToString());

        Assert.Empty(Assert.Single(await PublicForms(_off)).GetProperty("voices").EnumerateArray());

        // «Ascolta» della home: la voce pubblicata c'è solo con la pubblicazione accesa; senza, l'elenco è vuoto.
        async Task<JsonElement> Heard(WebApplicationFactory<Program> f) => (await J(await f.CreateClient().GetAsync("/v1/home"))).GetProperty("heard");
        // La home sta in cache 60 secondi: la prova interroga i due server con cache propria (ogni factory ha la sua).
        Assert.Contains(voice, (await Heard(_on)).EnumerateArray().Select(h => h.GetProperty("id").GetGuid()));
        Assert.Empty((await Heard(_off)).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await Listen(NewClient(_off), voice)).StatusCode);
    }

    // ---- decidere ------------------------------------------------------------------------

    [Fact]
    public async Task La_decisione_sulla_voce_si_dice_sempre_e_la_forma_puo_passare_senza()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p, voice) = await Sent(a);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Approve(cur, p, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Approve(cur, p, new { voice = "reject" })).StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(p));
        Assert.Equal(HttpStatusCode.OK, (await Approve(cur, p, new { voice = "reject", voiceReason = "Non si sente bene." })).StatusCode);
        Assert.Equal(ProposalStatus.Approved, await Status(p));
        var row = await Row(voice);
        Assert.Equal(RecordingStatus.Rejected, row.Status);
        var mine = (await J(await a.GetAsync("/v1/me/proposals"))).EnumerateArray().Single();
        Assert.Equal("approved", mine.GetProperty("status").GetString());
        Assert.Equal("Non si sente bene.", mine.GetProperty("voice").GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Listen(a, voice)).StatusCode);

        // «Annulla»: finché il file c'è, torna tutto com'era.
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{p}/undo", null)).StatusCode);
        Assert.Equal(RecordingStatus.Pending, (await Row(voice)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Listen(cur, voice)).StatusCode);
    }

    [Fact]
    public async Task Il_file_di_una_voce_rifiutata_si_cancella_passato_il_tempo_per_annullare()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p, voice) = await Sent(a);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{p}/reject", new { reason = "[ESEMPIO] no" })).StatusCode);
        var file = (await Row(voice)).FileName;
        var store = _on.Services.GetRequiredService<AudioStore>();
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow, default, store);
        Assert.True(FileExists(file));
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddMinutes(11), default, store);
        Assert.False(FileExists(file));
        Assert.Null((await Row(voice)).FileName);
        Assert.Equal(RecordingStatus.Rejected, (await Row(voice)).Status);                                              // la riga resta
    }

    [Fact]
    public async Task La_pulizia_non_toglie_il_file_di_un_rifiuto_annullato_mentre_lavora()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p, voice) = await Sent(a);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{p}/reject", new { reason = "[ESEMPIO] no" })).StatusCode);
        var file = (await Row(voice)).FileName;
        // Un «Annulla» a metà: la riga è bloccata, la pulizia l'ha già letta come rifiutata e aspetta.
        await using var undo = _pg.NewDb();
        await using var tx = await undo.Database.BeginTransactionAsync();
        await undo.Recordings.Where(r => r.Id == voice).ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RecordingStatus.Pending));
        await using var db = _pg.NewDb();
        var cleanup = Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddMinutes(11), default, _on.Services.GetRequiredService<AudioStore>());
        await Task.Delay(500);
        Assert.False(cleanup.IsCompleted);
        await tx.CommitAsync();
        await cleanup;
        Assert.True(FileExists(file));
        Assert.Equal(file, (await Row(voice)).FileName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task La_voce_tolta_da_un_curatore_non_si_ascolta_e_il_file_va_via_dopo_o_subito_con_l_account(bool cancellaAccount)
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p, voice) = await Sent(a);
        await Approve(cur, p);
        var file = (await Row(voice)).FileName;
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{p}/remove", new { recordingId = voice, reason = "[ESEMPIO] no" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Listen(cur, voice)).StatusCode);
        var store = _on.Services.GetRequiredService<AudioStore>();
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow, default, store);
        Assert.True(FileExists(file));
        if (cancellaAccount) Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync("/v1/me")).StatusCode);
        else await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddMinutes(11), default, store);
        Assert.False(FileExists(file));
        var row = await Row(voice);
        Assert.Null(row.FileName);
        Assert.Equal((RecordingStatus.Removed, "[ESEMPIO] no"), (row.Status, row.Reason));
    }

    [Fact]
    public async Task Anche_i_tentativi_rifiutati_contano_nel_limite_degli_invii()
    {
        await Load();
        var (a, _) = await SignIn("a");
        for (var i = 0; i < 60; i++) Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Send(a, adult: false)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Send(a)).StatusCode);
    }

    [Fact]
    public async Task Se_le_conversioni_sono_tutte_occupate_si_dice_di_riprovare()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Audio:Parallel"] = "0", ["Audio:WaitSeconds"] = "0" }).Build();
        var converter = new AudioConverter(config, Microsoft.Extensions.Logging.Abstractions.NullLogger<AudioConverter>.Instance);
        var result = await converter.ConvertAsync(new MemoryStream(Sound()), Path.Combine(_audio, "no.mp3"), default);
        Assert.Equal("busy", result.Error);
    }

    [Fact]
    public async Task Una_segnalazione_aperta_per_persona_e_bersaglio_e_la_nota_se_ne_va_con_l_account()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (uno, unoId) = await SignIn("uno");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p, _) = await Sent(a);
        await Approve(cur, p);
        Assert.Equal(HttpStatusCode.NoContent, (await uno.PostAsJsonAsync("/v1/reports", new { proposalId = p, reason = "place", note = "[ESEMPIO] nota" })).StatusCode);
        await using (var db = _pg.NewDb())
        {
            db.Reports.Add(new Report { Id = Guid.NewGuid(), ProposalId = p, ReporterId = unoId, Reason = "other", CreatedAt = DateTimeOffset.UtcNow });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());       // anche con la voce vuota
        }
        Assert.Equal(HttpStatusCode.NoContent, (await uno.DeleteAsync("/v1/me")).StatusCode);
        await using var after = _pg.NewDb();
        var report = await after.Reports.SingleAsync(r => r.ReporterId == unoId);
        Assert.Null(report.Note);
        Assert.Equal("place", report.Reason);
    }

    [Fact]
    public async Task Correggendo_la_grafia_la_voce_resta_solo_se_il_curatore_conferma()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p1, v1) = await Sent(a, "[ESEMPIO] uno");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Approve(cur, p1, new { text = "[ESEMPIO] unu" })).StatusCode);
        var ok = await Approve(cur, p1, new { text = "[ESEMPIO] unu", voiceSays = true });
        var approved = (await J(ok)).GetProperty("approvedId").GetGuid();
        Assert.Equal((RecordingStatus.Approved, approved), ((await Row(v1)).Status, (await Row(v1)).ProposalId));

        // dopo l'approvazione vale lo stesso
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cur.PostAsJsonAsync($"/v1/proposals/{approved}/correct", new { text = "[ESEMPIO] unù" })).StatusCode);
        var file = (await Row(v1)).FileName;
        Assert.Equal(HttpStatusCode.OK, (await cur.PostAsJsonAsync($"/v1/proposals/{approved}/correct", new { text = "[ESEMPIO] unù", voiceSays = false })).StatusCode);
        Assert.Equal(RecordingStatus.Removed, (await Row(v1)).Status);
        Assert.True(FileExists(file));                     // tolta da un curatore: il file se ne va con la pulizia
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddMinutes(11), default, _on.Services.GetRequiredService<AudioStore>());
        Assert.False(FileExists(file));
    }

    [Fact]
    public async Task Una_voce_su_una_forma_gia_approvata_si_aggiunge_a_quella_riga_e_si_annulla()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p1, _) = await Sent(a);
        await Approve(cur, p1);
        var (p2, v2) = await Sent(b);
        var res = await J(await Approve(cur, p2));
        Assert.Equal(p1, res.GetProperty("approvedId").GetGuid());
        Assert.Equal(p1, (await Row(v2)).ProposalId);
        Assert.Equal(ProposalStatus.Superseded, await Status(p2));
        Assert.Equal("approved", (await J(await b.GetAsync("/v1/me/proposals"))).EnumerateArray().Single().GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsync($"/v1/proposals/{p2}/undo", null)).StatusCode);
        Assert.Equal(ProposalStatus.Pending, await Status(p2));
        Assert.Equal((RecordingStatus.Pending, p2), ((await Row(v2)).Status, (await Row(v2)).ProposalId));
    }

    // ---- ritirare e andarsene ------------------------------------------------------------

    [Fact]
    public async Task Ritirare_toglie_il_file_e_chi_cancella_l_account_porta_via_tutte_le_sue_voci_anche_le_approvate()
    {
        await Load();
        var (a, aid) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p0, v0) = await Sent(a, "[ESEMPIO] ritirata");
        var f0 = (await Row(v0)).FileName;
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/v1/proposals/{p0}/withdraw", null)).StatusCode);
        Assert.False(FileExists(f0));
        Assert.Equal(RecordingStatus.Withdrawn, (await Row(v0)).Status);

        var (p1, v1) = await Sent(a, "[ESEMPIO] approvata");
        await Approve(cur, p1);
        var (_, v2) = await Sent(a, "[ESEMPIO] in attesa");
        var (f1, f2) = ((await Row(v1)).FileName, (await Row(v2)).FileName);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync("/v1/me")).StatusCode);
        Assert.False(FileExists(f1));                                              // la voce è un dato personale: va via anche l'approvata
        Assert.False(FileExists(f2));
        Assert.Equal(RecordingStatus.Removed, (await Row(v1)).Status);
        Assert.Null((await Row(v1)).FileName);
        Assert.Equal(RecordingStatus.Withdrawn, (await Row(v2)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Listen(NewClient(), v1)).StatusCode);
        Assert.Equal(ProposalStatus.Approved, await Status(p1));                    // il testo resta
        await using var db = _pg.NewDb();
        Assert.Null((await db.Users.SingleAsync(u => u.Id == aid)).Nickname);
    }

    [Fact]
    public async Task Cancellando_l_account_va_via_anche_la_voce_rifiutata_ancora_annullabile()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (p, v) = await Sent(a, "[ESEMPIO] rifiutata");
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync($"/v1/proposals/{p}/reject", new { reason = "[ESEMPIO] no" })).StatusCode);
        var file = (await Row(v)).FileName;
        Assert.True(FileExists(file));                                              // finestra dell'«Annulla»: il file c'è ancora
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync("/v1/me")).StatusCode);
        Assert.False(FileExists(file));
        Assert.Null((await Row(v)).FileName);
        Assert.Equal(RecordingStatus.Withdrawn, (await Row(v)).Status);
        await cur.PostAsync($"/v1/proposals/{p}/undo", null);
        Assert.NotEqual(RecordingStatus.Pending, (await Row(v)).Status);            // «Annulla» non rimette in revisione una voce senza file
    }

    [Fact]
    public async Task L_esportazione_dei_miei_dati_e_solo_mia_senza_segreti_e_con_un_limite()
    {
        await Load();
        var (a, aid) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (p, v) = await Sent(a, "[ESEMPIO] esportata");
        await Sent(b, "[ESEMPIO] di un altro");
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().GetAsync("/v1/me/export")).StatusCode);
        var res = await a.GetAsync("/v1/me/export");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("attachment", res.Content.Headers.ContentDisposition?.ToString());
        var text = await res.Content.ReadAsStringAsync();
        var json = System.Text.Json.JsonDocument.Parse(text).RootElement;
        Assert.Equal(p, json.GetProperty("proposals").EnumerateArray().Single().GetProperty("id").GetGuid());
        Assert.Equal(v, json.GetProperty("voices").EnumerateArray().Single().GetProperty("id").GetGuid());
        Assert.DoesNotContain("di un altro", text);
        foreach (var k in new[] { "cultureReports", "sayings", "meanings" }) Assert.Equal(System.Text.Json.JsonValueKind.Array, json.GetProperty(k).ValueKind);
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tokenHash", text, StringComparison.OrdinalIgnoreCase);
        await using (var db = _pg.NewDb())
            Assert.DoesNotContain((await db.Users.SingleAsync(u => u.Id == aid)).PasswordHash!, text);
        for (var i = 0; i < 4; i++) await a.GetAsync("/v1/me/export");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await a.GetAsync("/v1/me/export")).StatusCode);       // oltre il limite per ora
    }

    // ---- segnalare e togliere ------------------------------------------------------------

    [Fact]
    public async Task Segnalazioni_coda_della_lingua_e_chiusura()
    {
        await Load();
        var (a, _) = await SignIn("a");
        var (uno, _) = await SignIn("uno");
        var (due, _) = await SignIn("due");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (src, _) = await SignIn("src", curator: ["src"]);
        var (p, v) = await Sent(a);
        Task<HttpResponseMessage> Report(HttpClient c, string reason, Guid? rec = null) => c.PostAsJsonAsync("/v1/reports", new { proposalId = p, recordingId = rec, reason, note = "[ESEMPIO] nota" });
        Assert.Equal(HttpStatusCode.NotFound, (await Report(uno, "place")).StatusCode);                                // in attesa non si segnala
        await Approve(cur, p);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Report(NewClient(), "place")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Report(uno, "inventato")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Report(uno, "place", v)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Report(uno, "place", v)).StatusCode);                            // non si moltiplica
        Assert.Equal(HttpStatusCode.NoContent, (await Report(due, "unwanted_voice", v)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await src.GetAsync("/v1/review/reports?language=sdc")).StatusCode);
        var queue = (await J(await cur.GetAsync("/v1/review/reports?language=sdc"))).GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("proposalId").GetGuid() == p);
        Assert.Equal(2, queue.GetProperty("items").GetArrayLength());
        Assert.DoesNotContain("uno-", queue.ToString());                                                              // chi segnala non si vede
        Assert.DoesNotContain("reporter", queue.ToString(), StringComparison.OrdinalIgnoreCase);
        var list = await J(await cur.GetAsync($"/v1/review/list?language=sdc&status=reported&project={_slug}"));
        Assert.Equal(1, list.GetProperty("counts").GetProperty("reported").GetInt32());

        var close = new { proposalId = p, recordingId = v };
        Assert.Equal(HttpStatusCode.Forbidden, (await src.PostAsJsonAsync("/v1/review/reports/close", close)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PostAsJsonAsync("/v1/review/reports/close", close)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await cur.PostAsJsonAsync("/v1/review/reports/close", close)).StatusCode);
        var story = await J(await cur.GetAsync($"/v1/proposals/{p}/history"));
        var what = story.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("what").GetString()).ToList();
        Assert.Contains("reported", what);
        Assert.Contains("reports_closed", what);
        Assert.Contains(story.GetProperty("events").EnumerateArray(), e => e.GetProperty("what").GetString() == "reported"
            && e.GetProperty("reason").GetString() == "[ESEMPIO] nota");
    }

    [Fact]
    public async Task Curatore_o_amministratore_tolgono_la_voce_o_la_forma_con_un_motivo_e_la_pagina_cambia_subito()
    {
        await LoadArchive();
        var (a, _) = await SignIn("a");
        var (altro, _) = await SignIn("altro");
        var (cur, _) = await SignIn("cur", curator: ["sdc"]);
        var (adm, admId) = await SignIn("adm", admin: true);
        var (p, v) = await Sent(a);
        await Approve(cur, p);
        await altro.PostAsJsonAsync("/v1/reports", new { proposalId = p, recordingId = v, reason = "unwanted_voice" });
        Assert.Single(Assert.Single(await PublicForms()).GetProperty("voices").EnumerateArray());
        Assert.Contains(v.ToString(), (await J(await adm.GetAsync("/v1/admin/voices?q=" + _word))).ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await altro.GetAsync("/v1/admin/voices")).StatusCode);

        Task<HttpResponseMessage> Remove(HttpClient c, object body) => c.PostAsJsonAsync($"/v1/proposals/{p}/remove", body);
        Assert.Equal(HttpStatusCode.Forbidden, (await Remove(altro, new { recordingId = v, reason = "r" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Remove(adm, new { recordingId = v, reason = " " })).StatusCode);
        var file = (await Row(v)).FileName;
        Assert.Equal(HttpStatusCode.NoContent, (await Remove(adm, new { recordingId = v, reason = "[ESEMPIO] lo chiede chi parla" })).StatusCode);
        Assert.False(FileExists(file));
        Assert.Equal(HttpStatusCode.NotFound, (await Listen(adm, v)).StatusCode);
        Assert.Empty(Assert.Single(await PublicForms()).GetProperty("voices").EnumerateArray());                        // la forma resta
        Assert.Equal(HttpStatusCode.Conflict, (await Remove(adm, new { recordingId = v, reason = "r" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Remove(cur, new { reason = "[ESEMPIO] non si dice così" })).StatusCode);
        Assert.Equal(ProposalStatus.Removed, await Status(p));
        Assert.Empty(await PublicForms());
        var mine = (await J(await a.GetAsync("/v1/me/proposals"))).EnumerateArray().Single();
        Assert.Equal("removed", mine.GetProperty("status").GetString());
        Assert.Equal("[ESEMPIO] non si dice così", mine.GetProperty("rejectionReason").GetString());
        await using var db = _pg.NewDb();
        Assert.Contains(await db.StaffActions.Where(x => x.ActorId == admId).ToListAsync(), x => x.Kind == StaffActionKinds.VoiceRemoved);
        Assert.All(await db.Reports.Where(r => r.ProposalId == p).ToListAsync(), r => Assert.Equal("removed", r.Outcome));
        var removals = (await J(await adm.GetAsync("/v1/admin/register?filter=removals"))).GetProperty("items").EnumerateArray().Select(x => x.GetProperty("kind").GetString()).ToList();
        Assert.Contains("form_removed", removals);
        Assert.Contains("voice_removed", removals);
    }
}
