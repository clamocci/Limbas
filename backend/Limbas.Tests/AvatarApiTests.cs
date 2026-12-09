// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Images;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>L'immagine di profilo: il server non si fida del file, la tiene fuori dalle cartelle pubbliche e la dà in pubblico solo dove compare il soprannome. Serve ffmpeg sulla macchina.</summary>
[Collection("pg")]
public class AvatarApiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("limbas-img-").FullName;
    private readonly WebApplicationFactory<Program> _app;

    public AvatarApiTests(PostgresFixture pg)
    {
        _pg = pg;
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000",
                ["Avatars:StoragePath"] = Path.Combine(_dir, "avatars"), ["Audio:StoragePath"] = Path.Combine(_dir, "audio"), ["RateLimits:AvatarPostPerHour"] = "12",
            }));
            b.ConfigureServices(s => s.AddSingleton<IEmailSender>(_mail));
        });
    }

    public void Dispose() { _app.Dispose(); Directory.Delete(_dir, recursive: true); }

    private string Avatars => Path.Combine(_dir, "avatars");
    private HttpClient NewClient() { var c = _app.CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag, bool showName = true)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = NewClient();
        await c.PostAsJsonAsync("/v1/auth/link", new { email });
        var token = Regex.Match(_mail.Sent.Last(m => m.To == email).Body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        return (c, await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync());
    }

    /// <summary>Un'immagine di prova fatta con ffmpeg, con un commento nei metadati che non deve restare.</summary>
    private byte[] Picture(string extension, string size = "640x360", string[]? extra = null)
    {
        // Il ffmpeg di certe macchine non sa scrivere WebP (sa però leggerlo): un 1×1 senza perdita, già pronto.
        if (extension == "webp") return Convert.FromBase64String("UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==");
        var path = Path.Combine(_dir, $"src-{Guid.NewGuid():N}.{extension}");
        var info = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true };
        foreach (var a in new[] { "-loglevel", "error", "-f", "lavfi", "-i", $"testsrc=size={size}", "-frames:v", "1", "-metadata", "comment=SEGRETO-GPS" }.Concat(extra ?? []).Concat(["-y", path]))
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        var bytes = File.ReadAllBytes(path);
        File.Delete(path);
        return bytes;
    }

    private static Task<HttpResponseMessage> Put(HttpClient c, byte[] bytes, string type = "image/png")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);      // il server non se ne fida
        form.Add(file, "image", "foto.png");
        return c.PutAsync("/v1/me/avatar", form);
    }

    private static string Key(JsonElement me) => me.GetProperty("avatar").GetString()!;
    private string[] Files() => Directory.Exists(Avatars) ? Directory.GetFiles(Avatars) : [];

    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    [InlineData("webp")]
    public async Task Un_formato_ammesso_diventa_un_jpeg_quadrato_di_256_px_senza_metadati(string extension)
    {
        var (c, _) = await SignIn("a");
        var res = await Put(c, Picture(extension), type: "application/x-qualunque");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var key = Key(await J(res));
        Assert.Matches("^[0-9a-f]{32}$", key);
        Assert.Equal(key, Key(await J(await c.GetAsync("/v1/me"))));
        var stored = Assert.Single(Files());
        var bytes = await File.ReadAllBytesAsync(stored);
        Assert.Equal([0xFF, 0xD8, 0xFF], bytes[..3]);                                                  // un JPEG, qualunque cosa sia arrivato
        Assert.DoesNotContain("SEGRETO-GPS", System.Text.Encoding.Latin1.GetString(bytes));
        Assert.Equal((256, 256), Dimensions(bytes));
        var got = await c.GetAsync($"/v1/avatars/{key}");
        Assert.Equal("image/jpeg", got.Content.Headers.ContentType!.MediaType);
        Assert.Equal(bytes, await got.Content.ReadAsByteArrayAsync());
    }

    /// <summary>Larghezza e altezza dal primo segmento SOF di un JPEG.</summary>
    private static (int, int) Dimensions(byte[] b)
    {
        for (var i = 2; i < b.Length - 9;)
        {
            if (b[i] != 0xFF) { i++; continue; }
            var marker = b[i + 1];
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC) return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
            i += 2 + ((b[i + 2] << 8) | b[i + 3]);
        }
        return (0, 0);
    }

    [Fact]
    public async Task Un_file_che_non_e_un_jpg_un_png_o_un_webp_si_rifiuta_qualunque_tipo_dichiari()
    {
        var (c, _) = await SignIn("b");
        async Task<string?> Why(byte[] bytes, string type = "image/png")
        {
            var res = await Put(c, bytes, type);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            return (await J(res)).GetProperty("reason").GetString();
        }
        Assert.Equal("unsupported_type", await Why("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"u8.ToArray(), "image/png"));
        Assert.Equal("unsupported_type", await Why("<!doctype html><script>alert(1)</script>"u8.ToArray(), "image/jpeg"));
        Assert.Equal("unsupported_type", await Why("GIF89a\x01\x00\x01\x00\x80\x00\x00\xff\xff\xff,\x00\x00\x00\x00\x01\x00\x01\x00\x00\x02\x02D\x01\x00;"u8.ToArray(), "image/png"));
        Assert.Equal("unsupported_type", await Why(Picture("bmp"), "image/png"));
        Assert.Equal("unreadable", await Why([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8, 9]));          // sembra un JPEG, non lo è
        Assert.Equal("too_big", await Why(new byte[AvatarConverter.MaxBytes + 1]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PutAsync("/v1/me/avatar", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Empty(Files());                                                                          // niente resta a metà
        Assert.Equal(JsonValueKind.Null, (await J(await c.GetAsync("/v1/me"))).GetProperty("avatar").ValueKind);
    }

    [Fact]
    public async Task Un_file_che_gonfia_in_memoria_si_rifiuta_e_non_lascia_niente()
    {
        var (c, _) = await SignIn("c");
        var res = await Put(c, Picture("png", "12000x12000", ["-vf", "format=gray"]));                  // sotto i 2 MB, ma 144 milioni di pixel
        Assert.True(res.StatusCode is HttpStatusCode.UnprocessableEntity, res.StatusCode.ToString());
        Assert.Equal("unreadable", (await J(res)).GetProperty("reason").GetString());
        Assert.Empty(Files());
    }

    [Fact]
    public async Task Servono_l_accesso_e_il_profilo_completo_e_il_numero_di_invii_ha_un_tetto()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(NewClient(), Picture("png"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient().DeleteAsync("/v1/me/avatar")).StatusCode);
        var (c, _) = await SignIn("d");
        var png = Picture("png");
        for (var i = 0; i < 12; i++) Assert.Equal(HttpStatusCode.OK, (await Put(c, png)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Put(c, png)).StatusCode);
        Assert.Single(Files());                                                                         // le immagini vecchie se ne vanno
    }

    [Fact]
    public async Task L_immagine_e_pubblica_solo_se_il_soprannome_si_mostra_altrimenti_la_vede_solo_lei()
    {
        var (a, aId) = await SignIn("e", showName: true);
        var (b, _) = await SignIn("f");
        var key = Key(await J(await Put(a, Picture("png"))));
        var anon = NewClient();

        var publicRes = await anon.GetAsync($"/v1/avatars/{key}");
        Assert.Equal(HttpStatusCode.OK, publicRes.StatusCode);
        Assert.Equal("nosniff", publicRes.Headers.GetValues("X-Content-Type-Options").Single());

        // Spunta tolta: sparisce per tutti, tranne che per lei.
        var me = await J(await a.GetAsync("/v1/me"));
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/v1/me", new { nickname = me.GetProperty("nickname").GetString(), showName = false, acceptTerms = true, over14 = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/v1/avatars/{key}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/v1/avatars/{key}")).StatusCode);
        var mine = await a.GetAsync($"/v1/avatars/{key}");
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        Assert.Contains("no-store", mine.Headers.CacheControl!.ToString());

        // Persona sospesa: neanche con la spunta.
        Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/v1/me", new { nickname = me.GetProperty("nickname").GetString(), showName = true, acceptTerms = true, over14 = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync($"/v1/avatars/{key}")).StatusCode);
        await using (var db = _pg.NewDb()) await db.Users.Where(u => u.Id == aId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/v1/avatars/{key}")).StatusCode);

        // Una chiave che non è una chiave non arriva mai al disco.
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/v1/avatars/..%2F..%2Fetc%2Fpasswd")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/v1/avatars/{Guid.NewGuid():N}")).StatusCode);
    }

    [Fact]
    public async Task Fra_chi_ha_aiutato_compare_l_immagine_solo_di_chi_mostra_il_soprannome()
    {
        var slug = "av" + Guid.NewGuid().ToString("N")[..8];
        var (a, aId) = await SignIn("g", showName: true);
        var (b, bId) = await SignIn("h", showName: false);
        var keyA = Key(await J(await Put(a, Picture("png"))));
        await Put(b, Picture("png"));
        await using (var db = _pg.NewDb())
        {
            var project = new Project { Id = Guid.NewGuid(), Slug = slug, Name = "Grazie", UploadTokenHash = ProjectTokens.Hash(ProjectTokens.Generate()), AllowsVariants = true, AllLanguages = true };
            db.Projects.Add(project);
            foreach (var author in new[] { aId, bId })
            {
                var unit = new Unit { Id = Guid.NewGuid(), ProjectId = project.Id, Text = "[ESEMPIO] parola " + author, Context = "" };
                db.Units.Add(unit);
                db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unit.Id, LanguageCode = "sdc", Text = "[ESEMPIO] forma" + author, AuthorId = author, Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow });
            }
            await db.SaveChangesAsync();
        }
        var raw = await (await NewClient().GetAsync($"/v1/projects/{slug}/progress")).Content.ReadAsStringAsync();
        var sdc = JsonDocument.Parse(raw).RootElement.GetProperty("languages").EnumerateArray().Single(l => l.GetProperty("code").GetString() == "sdc");
        var people = sdc.GetProperty("people").EnumerateArray().ToList();
        var one = Assert.Single(people);
        Assert.Equal(keyA, one.GetProperty("avatar").GetString());
        Assert.Single(sdc.GetProperty("contributors").EnumerateArray());      // l'elenco dei nomi dell'app Macondo non cambia
        await using var cleanup = _pg.NewDb();
        var projectId = await cleanup.Projects.Where(x => x.Slug == slug).Select(x => x.Id).SingleAsync();
        await cleanup.Proposals.Where(p => cleanup.Units.Any(u => u.Id == p.UnitId && u.ProjectId == projectId)).ExecuteDeleteAsync();
        await cleanup.Units.Where(u => u.ProjectId == projectId).ExecuteDeleteAsync();
        await cleanup.Projects.Where(x => x.Id == projectId).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task La_pulizia_toglie_i_file_senza_riga_ma_non_quelli_in_uso_ne_quelli_recenti()
    {
        var (a, _) = await SignIn("p");
        var used = Key(await J(await Put(a, Picture("png"))));
        Directory.CreateDirectory(Avatars);
        string Fake(bool old) { var k = AvatarStore.NewKey(); var p = Path.Combine(Avatars, k + ".jpg"); File.WriteAllBytes(p, [1, 2, 3]); if (old) File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddHours(-1)); return k; }
        var orphan = Fake(old: true);
        var fresh = Fake(old: false);
        await using var db = _pg.NewDb();
        await Cleanup.RunOnceAsync(db, DateTimeOffset.UtcNow, default, null, _app.Services.GetRequiredService<AvatarStore>());
        Assert.False(File.Exists(Path.Combine(Avatars, orphan + ".jpg")));
        Assert.True(File.Exists(Path.Combine(Avatars, fresh + ".jpg")));
        Assert.True(File.Exists(Path.Combine(Avatars, used + ".jpg")));
    }

    [Fact]
    public async Task Due_invii_insieme_lasciano_un_solo_file()
    {
        var (a, _) = await SignIn("q");
        var png = Picture("png");
        var risposte = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Put(a, png)));
        Assert.All(risposte, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single(Files());
        Assert.Equal(Path.GetFileNameWithoutExtension(Files()[0]), Key(await J(await a.GetAsync("/v1/me"))));
    }

    [Fact]
    public async Task Togliere_l_immagine_cancella_il_file_e_cancellare_l_account_pure()
    {
        var (a, aId) = await SignIn("i");
        var key = Key(await J(await Put(a, Picture("png"))));
        Assert.Single(Files());
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync("/v1/me/avatar")).StatusCode);
        Assert.Empty(Files());
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"/v1/avatars/{key}")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await J(await a.GetAsync("/v1/me"))).GetProperty("avatar").ValueKind);

        // Cambiarla sostituisce il file; cancellare l'account lo porta via.
        var first = Key(await J(await Put(a, Picture("png"))));
        var second = Key(await J(await Put(a, Picture("jpg"))));
        Assert.NotEqual(first, second);
        Assert.Single(Files());
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync("/v1/me")).StatusCode);
        Assert.Empty(Files());
        await using var db = _pg.NewDb();
        Assert.Null((await db.Users.SingleAsync(u => u.Id == aId)).AvatarFile);
        Assert.Equal(HttpStatusCode.NotFound, (await NewClient().GetAsync($"/v1/avatars/{second}")).StatusCode);
    }
}
