// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>Le «Note» dei contributi di Cultura e la registrazione di chi legge una poesia. Dati [ESEMPIO]. Serve ffmpeg.</summary>
[Collection("pg-cultura")]
public class CulturaLettureTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly string _audio = Directory.CreateTempSubdirectory("limbas-letture-").FullName;
    private readonly string _src = Directory.CreateTempSubdirectory("limbas-letture-src-").FullName;
    private readonly WebApplicationFactory<Program> _on, _off;

    public CulturaLettureTests(PostgresFixture pg)
    {
        _pg = pg;
        using (var db = pg.NewDb()) db.Database.ExecuteSqlRaw("TRUNCATE limbas.culture_readings, limbas.culture_lines, limbas.culture_items, limbas.culture_authors CASCADE");
        _on = Factory(publish: true);
        _off = Factory(publish: false);
    }

    private WebApplicationFactory<Program> Factory(bool publish) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    {
        b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:LimbasDb"] = _pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:PublicPerMinute"] = "100000",
            ["RateLimits:AuthPerHour"] = "1000", ["Public:CacheSeconds"] = "0", ["Audio:StoragePath"] = _audio, ["Voices:Publish"] = publish ? "true" : "false",
        }));
        b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
    });

    public void Dispose()
    {
        _on.Dispose();
        _off.Dispose();
        Directory.Delete(_audio, recursive: true);
        Directory.Delete(_src, recursive: true);
    }

    // ---- aiuti ----------------------------------------------------------------------------

    private HttpClient NewClient(WebApplicationFactory<Program>? f = null) { var c = (f ?? _on).CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    private int Files() => Directory.GetFiles(_audio, "*", SearchOption.AllDirectories).Length;

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag, bool curator = false, bool admin = false)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        if (curator) { db.Curators.Add(new Curator { UserId = id, LanguageCode = "nuorese" }); await db.SaveChangesAsync(); }
        if (admin) await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        return (c, id);
    }

    private static JsonObject Text(string kind, string? note = null)
    {
        var o = new JsonObject
        {
            ["kind"] = kind, ["title"] = "[ESEMPIO] Titolo da leggere", ["language"] = "nuorese", ["origin"] = new JsonObject { ["kind"] = "quaderno" }, ["consent"] = true,
            ["topics"] = new JsonArray("natura"), ["verses"] = new JsonArray(new JsonObject { ["text"] = "[ESEMPIO] verso", ["translation"] = "[ESEMPIO] riga" }),
        };
        if (kind == "poesia")
        {
            o["newAuthor"] = new JsonObject { ["name"] = "Zzautore Lettura", ["place"] = "Paese di Prova", ["born"] = 1921, ["died"] = 1998 };
            o["relation"] = "erede";
        }
        if (note is not null) o["note"] = note;
        return o;
    }

    private static async Task<string> Submit(HttpClient c, JsonObject body)
    {
        var r = await c.PostAsJsonAsync("/v1/culture/contributions", body);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await J(r)).GetProperty("id").GetString()!;
    }

    private byte[] Sound(double seconds = 2)
    {
        var path = Path.Combine(_src, $"{Guid.NewGuid():N}.ogg");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true };
        foreach (var a in new[] { "-loglevel", "error", "-f", "lavfi", "-i", $"sine=frequency=440:duration={seconds.ToString(CultureInfo.InvariantCulture)}", "-metadata", "title=SEGRETO", "-y", path })
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var errors = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, errors);
        return File.ReadAllBytes(path);
    }

    private Task<HttpResponseMessage> Send(HttpClient c, string id, double seconds = 2, string speaker = "self", bool adult = true, bool agreed = false,
        string version = CultureReading.CurrentConsent, byte[]? audio = null)
    {
        var file = new ByteArrayContent(audio ?? Sound(seconds));
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/ogg");
        var form = new MultipartFormDataContent
        {
            { new StringContent(speaker), "speaker" }, { new StringContent(adult ? "true" : "false"), "adult" }, { new StringContent(agreed ? "true" : "false"), "agreed" },
            { new StringContent(version), "consentVersion" }, { file, "audio", "lettura" },
        };
        return c.PutAsync($"/v1/culture/contributions/{id}/reading", form);
    }

    private async Task<Guid> Sent(HttpClient c, string id, double seconds = 2)
    {
        var r = await Send(c, id, seconds);
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await J(r)).GetProperty("id").GetGuid();
    }

    private static async Task<string> Error(HttpResponseMessage r, HttpStatusCode status)
    {
        Assert.Equal(status, r.StatusCode);
        return (await J(r)).GetProperty("error").GetString()!;
    }

    private async Task<CultureReading> Row(Guid id) { await using var db = _pg.NewDb(); return await db.CultureReadings.SingleAsync(r => r.Id == id); }

    private static Task<HttpResponseMessage> Approve(HttpClient curator, string id, object? body = null) => curator.ApproveCulture(id, body ?? new { });
    private static string Audio(Guid reading) => $"/v1/culture/readings/{reading}/audio";

    // ---- note ------------------------------------------------------------------------------

    [Theory]
    [InlineData("poesia")]
    [InlineData("filastrocca")]
    public async Task Le_note_vanno_dal_modulo_alla_revisione_alla_pagina(string kind)
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Text(kind, "  [ESEMPIO] Prima   riga.\r\n\r\n\r\n\r\nSeconda riga.  "));
        const string clean = "[ESEMPIO] Prima riga.\n\nSeconda riga.";
        Assert.Equal(clean, (await J(await anna.GetAsync($"/v1/culture/contributions/{id}"))).GetProperty("note").GetString());
        Assert.Equal(clean, (await J(await curatore.GetAsync($"/v1/review/culture/{id}"))).GetProperty("item").GetProperty("note").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await Approve(curatore, id, new { note = "[ESEMPIO] Corretta dal curatore." })).StatusCode);
        Assert.Equal("[ESEMPIO] Corretta dal curatore.", (await J(await NewClient().GetAsync($"/v1/culture/{id}"))).GetProperty("note").GetString());
    }

    [Fact]
    public async Task Le_note_si_possono_togliere_e_hanno_un_massimo()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        foreach (var bad in new[] { new string('x', CultureContributions.ExplanationMax + 1), "[ESEMPIO] <b>no</b>" })
        {
            var r = await anna.PostAsJsonAsync("/v1/culture/contributions", Text("filastrocca", bad));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
            Assert.Contains("note", (await J(r)).GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
        }
        var id = await Submit(anna, Text("filastrocca", new string('x', CultureContributions.ExplanationMax)));
        Assert.Equal(HttpStatusCode.NoContent, (await Approve(curatore, id, new { note = "" })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await J(await NewClient().GetAsync($"/v1/culture/{id}"))).GetProperty("note").ValueKind);
    }

    // ---- la registrazione ------------------------------------------------------------------

    [Fact]
    public async Task In_attesa_la_ascoltano_solo_chi_l_ha_mandata_e_il_curatore_e_approvata_si_ascolta_in_pubblico()
    {
        var (anna, _) = await SignIn("anna");
        var (bruno, _) = await SignIn("bruno");
        var (curatore, curatorId) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Text("poesia"));
        var reading = await Sent(anna, id, 100);       // più dei 15 secondi delle parole
        Assert.Equal(1, Files());

        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync(Audio(reading))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bruno.GetAsync(Audio(reading))).StatusCode);
        var own = await anna.GetAsync(Audio(reading));
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("audio/mpeg", own.Content.Headers.ContentType!.MediaType);
        Assert.DoesNotContain("SEGRETO", System.Text.Encoding.Latin1.GetString(await own.Content.ReadAsByteArrayAsync()));
        for (var i = 0; i < 2; i++) Assert.Equal(HttpStatusCode.OK, (await curatore.GetAsync(Audio(reading))).StatusCode);
        await using (var db = _pg.NewDb())
            Assert.Equal(1, await db.StaffActions.CountAsync(a => a.ActorId == curatorId && a.RecordingId == reading && a.Kind == StaffActionKinds.VoiceListened));

        var detail = await J(await curatore.GetAsync($"/v1/review/culture/{id}"));
        Assert.Equal(reading, detail.GetProperty("reading").GetProperty("id").GetGuid());
        Assert.Equal("pending", detail.GetProperty("reading").GetProperty("status").GetString());

        // Senza una scelta sulla registrazione (o con un'altra registrazione) non si approva niente.
        Assert.Equal("reading_undecided", await Error(await Approve(curatore, id), HttpStatusCode.Conflict));
        Assert.Equal("reading_changed", await Error(await Approve(curatore, id, new { readingId = Guid.NewGuid(), readingApproved = true }), HttpStatusCode.Conflict));
        Assert.Equal(HttpStatusCode.NoContent, (await Approve(curatore, id, new { readingId = reading, readingApproved = true })).StatusCode);

        var page = await J(await NewClient().GetAsync($"/v1/culture/{id}"));
        Assert.Equal(reading, page.GetProperty("reading").GetProperty("id").GetGuid());
        Assert.InRange(page.GetProperty("reading").GetProperty("seconds").GetDouble(), 99, 101);
        Assert.Equal(HttpStatusCode.OK, (await NewClient().GetAsync(Audio(reading))).StatusCode);

        // Con la pubblicazione delle voci spenta non si annuncia e non si ascolta.
        Assert.Equal(JsonValueKind.Null, (await J(await NewClient(_off).GetAsync($"/v1/culture/{id}"))).GetProperty("reading").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient(_off).GetAsync(Audio(reading))).StatusCode);

        // Pubblicata: chi l'ha mandata non la cambia più.
        Assert.Equal("not_pending", await Error(await Send(anna, id), HttpStatusCode.Conflict));
        Assert.Equal("not_pending", await Error(await anna.DeleteAsync($"/v1/culture/contributions/{id}/reading"), HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Rifiutare_la_registrazione_chiede_un_motivo_e_il_testo_esce_senza()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Text("poesia"));
        var reading = await Sent(anna, id);

        Assert.Equal("reason_required", await Error(await Approve(curatore, id, new { readingId = reading, readingApproved = false }), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await Approve(curatore, id, new { readingId = reading, readingApproved = false, readingReason = "[ESEMPIO] Si sente male." })).StatusCode);

        Assert.Equal(0, Files());
        Assert.Equal(RecordingStatus.Rejected, (await Row(reading)).Status);
        Assert.Equal(JsonValueKind.Null, (await J(await NewClient().GetAsync($"/v1/culture/{id}"))).GetProperty("reading").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await anna.GetAsync(Audio(reading))).StatusCode);
        var mine = (await J(await anna.GetAsync("/v1/me/culture"))).GetProperty("items")[0];
        Assert.Equal("approved", mine.GetProperty("status").GetString());
        Assert.Equal("[ESEMPIO] Si sente male.", mine.GetProperty("reading").GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Servono_consenso_poesia_propria_e_al_massimo_tre_minuti()
    {
        var (anna, _) = await SignIn("anna");
        var (bruno, _) = await SignIn("bruno");
        var id = await Submit(anna, Text("poesia"));
        var rhyme = await Submit(anna, Text("filastrocca"));

        Assert.Equal("consent_required", await Error(await Send(anna, id, adult: false), HttpStatusCode.UnprocessableEntity));
        Assert.Equal("consent_required", await Error(await Send(anna, id, speaker: "other"), HttpStatusCode.UnprocessableEntity));
        Assert.Equal("consent_changed", await Error(await Send(anna, id, version: "voce-2026-12-13"), HttpStatusCode.Conflict));
        Assert.Equal("voice_not_allowed", await Error(await Send(anna, rhyme), HttpStatusCode.UnprocessableEntity));
        Assert.Equal("not_found", await Error(await Send(bruno, id), HttpStatusCode.NotFound));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(NewClient(), id)).StatusCode);
        var long_ = await Send(anna, id, seconds: 182);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, long_.StatusCode);
        Assert.Equal("too_long", (await J(long_)).GetProperty("reason").GetString());
        var big = await Send(anna, id, audio: new byte[AudioConverter.ReadingMaxBytes + 1]);
        Assert.False(big.IsSuccessStatusCode);
        Assert.Equal(0, Files());

        Assert.Equal(HttpStatusCode.Created, (await Send(anna, id, speaker: "other", agreed: true)).StatusCode);
        await using var db = _pg.NewDb();
        var row = await db.CultureReadings.SingleAsync();
        Assert.True(row.OtherSpeaker);
        Assert.Equal(CultureReading.CurrentConsent, row.ConsentVersion);
    }

    [Fact]
    public async Task Rimandare_sostituisce_e_togliere_o_ritirare_cancella_il_file()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var id = await Submit(anna, Text("poesia"));
        var first = await Sent(anna, id);
        var second = await Sent(anna, id);
        Assert.Equal(1, Files());
        Assert.Equal(RecordingStatus.Withdrawn, (await Row(first)).Status);
        Assert.Equal(second, (await J(await anna.GetAsync($"/v1/culture/contributions/{id}"))).GetProperty("reading").GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"/v1/culture/contributions/{id}/reading")).StatusCode);
        Assert.Equal(0, Files());
        Assert.Equal(JsonValueKind.Null, (await J(await anna.GetAsync($"/v1/culture/contributions/{id}"))).GetProperty("reading").ValueKind);

        var third = await Sent(anna, id);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync($"/v1/culture/contributions/{id}")).StatusCode);
        Assert.Equal(0, Files());
        Assert.Equal(RecordingStatus.Withdrawn, (await Row(third)).Status);

        // Rifiutando il testo se ne va anche la registrazione.
        var other = await Submit(anna, Text("poesia").Also(o => o["title"] = "[ESEMPIO] Un altro titolo"));
        var fourth = await Sent(anna, other);
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.PostAsJsonAsync($"/v1/review/culture/{other}/reject", new { reason = "[ESEMPIO] no" })).StatusCode);
        Assert.Equal(0, Files());
        Assert.Equal(RecordingStatus.Rejected, (await Row(fourth)).Status);
    }

    [Fact]
    public async Task Il_curatore_toglie_la_registrazione_pubblicata_e_chi_amministra_la_trova()
    {
        var (anna, _) = await SignIn("anna");
        var (bruno, _) = await SignIn("bruno");
        var (curatore, _) = await SignIn("cura", curator: true);
        var (admin, _) = await SignIn("capo", admin: true);
        var id = await Submit(anna, Text("poesia"));
        var reading = await Sent(anna, id);
        Assert.Equal(HttpStatusCode.NoContent, (await Approve(curatore, id, new { readingId = reading, readingApproved = true })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await bruno.GetAsync("/v1/admin/readings")).StatusCode);
        var found = await J(await admin.GetAsync("/v1/admin/readings?q=leggere"));
        Assert.Equal(reading, found[0].GetProperty("readingId").GetGuid());

        var url = $"/v1/culture/readings/{reading}/remove";
        Assert.Equal(HttpStatusCode.Forbidden, (await bruno.PostAsJsonAsync(url, new { reason = "[ESEMPIO] no" })).StatusCode);
        Assert.Equal("reason_required", await Error(await curatore.PostAsJsonAsync(url, new { reason = " " }), HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, (await curatore.PostAsJsonAsync(url, new { reason = "[ESEMPIO] Lo chiede chi legge." })).StatusCode);
        Assert.Equal(1, Files());      // tolta da un curatore: il file se ne va con la pulizia
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddMinutes(11), default, _on.Services.GetRequiredService<AudioStore>());
        Assert.Equal(0, Files());
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync(Audio(reading))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await NewClient().GetAsync($"/v1/culture/{id}")).StatusCode);      // il testo resta
    }

    [Fact]
    public async Task Cancellare_l_account_toglie_le_registrazioni_coi_file_e_scarica_i_dati_le_elenca()
    {
        var (anna, _) = await SignIn("anna");
        var (curatore, _) = await SignIn("cura", curator: true);
        var published = await Submit(anna, Text("poesia", "[ESEMPIO] una nota"));
        var approved = await Sent(anna, published);
        Assert.Equal(HttpStatusCode.NoContent, (await Approve(curatore, published, new { readingId = approved, readingApproved = true })).StatusCode);
        var waiting = await Submit(anna, Text("poesia").Also(o => { o["title"] = "[ESEMPIO] In attesa"; o.Remove("newAuthor"); o["newAuthor"] = new JsonObject { ["name"] = "Zzautrice Seconda", ["place"] = "Altro Paese", ["born"] = 1930, ["died"] = 1990 }; }));
        var pending = await Sent(anna, waiting);
        Assert.Equal(2, Files());

        var export = await (await anna.GetAsync("/v1/me/export")).Content.ReadAsStringAsync();
        Assert.Contains("cultureReadings", export);
        Assert.Contains($"/v1/culture/readings/{approved}/audio", export);
        Assert.Contains("[ESEMPIO] una nota", export);

        Assert.Equal(HttpStatusCode.NoContent, (await anna.DeleteAsync("/v1/me")).StatusCode);
        Assert.Equal(0, Files());
        Assert.Equal(RecordingStatus.Removed, (await Row(approved)).Status);
        Assert.Equal(RecordingStatus.Withdrawn, (await Row(pending)).Status);
        Assert.Null((await Row(approved)).FileName);
    }

    [Fact]
    public async Task La_pulizia_toglie_i_file_rimasti_e_le_righe_senza_elemento()
    {
        var (anna, _) = await SignIn("anna");
        var id = await Submit(anna, Text("poesia"));
        var reading = await Sent(anna, id);
        var store = _on.Services.GetRequiredService<AudioStore>();

        // L'elemento cambia per un'altra strada: la registrazione lo segue.
        await using (var db = _pg.NewDb()) await db.CultureItems.Where(i => i.Id == id).ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, CultureStatus.Removed));
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow, default, store);
        Assert.Equal(RecordingStatus.Removed, (await Row(reading)).Status);
        Assert.Equal(1, Files());      // tolta: il file resta per il tempo delle rifiutate
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow.AddMinutes(11), default, store);
        Assert.Equal(0, Files());

        // Elemento cancellato: via file e riga.
        var other = await Submit(anna, Text("poesia").Also(o => o["title"] = "[ESEMPIO] Da cancellare"));
        var second = await Sent(anna, other);
        await using (var db = _pg.NewDb())
        {
            await db.CultureLines.Where(l => l.ItemId == other).ExecuteDeleteAsync();
            await db.CultureItems.Where(i => i.Id == other).ExecuteDeleteAsync();
        }
        await using (var db = _pg.NewDb()) await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow, default, store);
        Assert.Equal(0, Files());
        await using (var db = _pg.NewDb()) Assert.False(await db.CultureReadings.AnyAsync(r => r.Id == second));
    }
}

file static class JsonObjectExtensions
{
    public static JsonObject Also(this JsonObject o, Action<JsonObject> change) { change(o); return o; }
}
