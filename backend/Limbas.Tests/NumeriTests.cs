// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>
/// I «Numeri» (fase 0 e revisori). Ogni test ha il suo anno (l'orologio è fisso al 15 giugno di quell'anno): il database è condiviso con gli altri test
/// e i totali sono globali, quindi i dati di un test non finiscono mai nel periodo di un altro. Le persone sono inventate.
/// </summary>
[Collection("pg")]
public class NumeriTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private static int _year = 2040;
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly FixedClock _clock;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly int _y = Interlocked.Increment(ref _year);
    private readonly string _lang = "n" + Guid.NewGuid().ToString("N")[..10];
    private readonly Guid _project = Guid.NewGuid();
    private readonly List<Guid> _units = [];
    private readonly List<Guid> _users = [];
    private DateTimeOffset Now => _clock.Now;

    public NumeriTests(PostgresFixture pg)
    {
        _pg = pg;
        _clock = new FixedClock(new DateTimeOffset(_y, 6, 15, 10, 0, 0, TimeSpan.Zero));
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000", ["Numbers:ReviewerStatsEnabled"] = "true" }));
            b.ConfigureServices(s => { s.AddSingleton<TimeProvider>(_clock); s.AddSingleton<Limbas.Application.IEmailSender>(_mail); });
        });
        using var db = pg.NewDb();
        db.Languages.Add(new Language { Code = _lang, Name = "Lingua " + _lang });
        db.Projects.Add(new Project { Id = _project, Slug = "p" + _lang, Name = "Prova" });
        db.SaveChanges();
    }

    /// <summary>La lingua e le proposte di prova non restano: altri test contano le lingue e le code.</summary>
    public void Dispose()
    {
        _factory.Dispose();
        using var db = _pg.NewDb();
        var proposals = db.Proposals.Where(p => p.LanguageCode == _lang).Select(p => p.Id);
        db.ProposalEvents.Where(e => proposals.Contains(e.ProposalId)).ExecuteDelete();
        db.Reports.Where(r => proposals.Contains(r.ProposalId)).ExecuteDelete();
        db.Recordings.Where(r => proposals.Contains(r.ProposalId)).ExecuteDelete();
        db.Skips.Where(k => k.LanguageCode == _lang).ExecuteDelete();
        db.Proposals.Where(p => p.LanguageCode == _lang).ExecuteUpdate(u => u.SetProperty(p => p.OriginalProposalId, (Guid?)null));
        db.Proposals.Where(p => p.LanguageCode == _lang).ExecuteDelete();
        db.Units.Where(u => _units.Contains(u.Id)).ExecuteDelete();
        db.Curators.Where(c => c.LanguageCode == _lang).ExecuteDelete();
        db.Projects.Where(p => p.Id == _project).ExecuteDelete();
        db.Languages.Where(l => l.Code == _lang).ExecuteDelete();
        db.Sessions.Where(x => _users.Contains(x.UserId)).ExecuteDelete();
        db.LoginTokens.Where(x => _users.Contains(x.UserId)).ExecuteDelete();
        db.Users.Where(u => _users.Contains(u.Id)).ExecuteDelete();
    }

    // ---- aiuti ---------------------------------------------------------------------------

    private HttpClient NewClient(WebApplicationFactory<Program>? factory = null) { var c = (factory ?? _factory).CreateClient(); c.DefaultRequestHeaders.Add("Origin", Origin); return c; }
    private static async Task<JsonElement> J(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>Una persona che ha fatto l'accesso (con la sessione), con le lingue da curatore e, se serve, amministratore.</summary>
    private async Task<(HttpClient Client, Guid Id, string Email, string Nick)> SignIn(string tag, bool curator = false, bool admin = false, WebApplicationFactory<Program>? factory = null)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var nick = $"{tag}-{Guid.NewGuid():N}"[..14];
        var c = NewClient(factory);
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = nick, showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        _users.Add(id);
        if (curator) db.Curators.Add(new Curator { UserId = id, LanguageCode = _lang, CreatedAt = Now.AddDays(-200) });
        if (admin) await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        await db.SaveChangesAsync();
        return (c, id, email, nick);
    }

    /// <summary>Un curatore senza sessione, per i dati.</summary>
    private async Task<(Guid Id, string Nick, string Email)> Curator(string tag, DateTimeOffset? since = null)
    {
        var (id, nick, email) = (Guid.NewGuid(), $"{tag}-{Guid.NewGuid():N}"[..14], $"{tag}.{Guid.NewGuid():N}@esempio.it");
        _users.Add(id);
        await using var db = _pg.NewDb();
        db.Users.Add(new User { Id = id, Email = email, Nickname = nick, CreatedAt = Now.AddDays(-300), EmailConfirmedAt = Now.AddDays(-300), ConsentAt = Now.AddDays(-300) });
        await db.SaveChangesAsync();
        db.Curators.Add(new Curator { UserId = id, LanguageCode = _lang, CreatedAt = since ?? Now.AddDays(-200) });
        await db.SaveChangesAsync();
        return (id, nick, email);
    }

    private async Task<Guid> Unit(Guid? project = null)
    {
        var id = Guid.NewGuid();
        _units.Add(id);
        await using var db = _pg.NewDb();
        db.Units.Add(new Unit { Id = id, ProjectId = project ?? _project, Text = "u" + id.ToString("N"), Context = "", Active = true });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> Proposal(Guid unit, DateTimeOffset created, ProposalStatus status = ProposalStatus.Pending, string? text = null, Guid? author = null, Guid? original = null,
        string? lang = null, ProposalOrigin origin = ProposalOrigin.User)
    {
        var id = Guid.NewGuid();
        await using var db = _pg.NewDb();
        db.Proposals.Add(new Proposal { Id = id, UnitId = unit, LanguageCode = lang ?? _lang, Text = text ?? "t" + id.ToString("N")[..10], AuthorId = author, Origin = origin, Status = status, CreatedAt = created, OriginalProposalId = original });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task Event(Guid proposal, Guid? actor, ProposalStatus? from, ProposalStatus to, string? reason, DateTimeOffset at)
    {
        await using var db = _pg.NewDb();
        db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = proposal, ActorId = actor, FromStatus = from, ToStatus = to, Reason = reason, At = at });
        await db.SaveChangesAsync();
    }

    /// <summary>Una proposta arrivata `age` prima e approvata/rifiutata da `actor` all'istante `at`.</summary>
    private async Task<Guid> Decided(Guid actor, DateTimeOffset at, TimeSpan age, bool approve, Guid? unit = null, string? reason = null)
    {
        var p = await Proposal(unit ?? await Unit(), at - age, approve ? ProposalStatus.Approved : ProposalStatus.Rejected);
        await Event(p, actor, ProposalStatus.Pending, approve ? ProposalStatus.Approved : ProposalStatus.Rejected, approve ? null : reason ?? "Dice un'altra cosa rispetto all'italiano.", at);
        return p;
    }

    private async Task SetStatus(Guid proposal, ProposalStatus status)
    {
        await using var db = _pg.NewDb();
        await db.Proposals.Where(p => p.Id == proposal).ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, status));
    }

    private static string Day(DateTimeOffset d) => d.ToString("yyyy-MM-dd");
    private string Window(int days = 30) => $"from={Day(Now.AddDays(1 - days))}&to={Day(Now)}";

    // ---- permessi ---------------------------------------------------------------------------

    [Fact]
    public async Task LeRotteAdminSonoSoloPerChiAmministra()
    {
        var anon = NewClient();
        var id = Guid.NewGuid();
        foreach (var url in new[] { "/v1/admin/metrics", "/v1/admin/reviewers", $"/v1/admin/reviewers/{id}", "/v1/review/me/numbers" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(url)).StatusCode);

        var curator = await SignIn("cur", curator: true);
        foreach (var url in new[] { "/v1/admin/metrics", "/v1/admin/reviewers", $"/v1/admin/reviewers/{curator.Id}" })
        {
            var r = await curator.Client.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            Assert.Equal("not_admin", (await J(r)).GetProperty("error").GetString());
        }
        var plain = await SignIn("plain");
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.Client.GetAsync("/v1/admin/metrics")).StatusCode);
        var denied = await plain.Client.GetAsync("/v1/review/me/numbers");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("not_a_curator", (await J(denied)).GetProperty("error").GetString());

        Assert.Equal(HttpStatusCode.OK, (await curator.Client.GetAsync("/v1/review/me/numbers")).StatusCode);
        var admin = await SignIn("adm", admin: true);
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.GetAsync("/v1/admin/metrics")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.GetAsync("/v1/admin/reviewers")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.GetAsync($"/v1/admin/reviewers/{Guid.NewGuid()}")).StatusCode);
    }

    // ---- periodo -------------------------------------------------------------------------------

    [Fact]
    public async Task IlPeriodoDiPartenzaSonoTrentaGiorniEIlMassimoVentiquattroMesi()
    {
        var admin = await SignIn("adm", admin: true);
        var d = await J(await admin.Client.GetAsync("/v1/admin/metrics"));
        Assert.Equal(30, d.GetProperty("period").GetProperty("days").GetInt32());
        Assert.Equal(Day(Now), d.GetProperty("period").GetProperty("to").GetString());
        Assert.Equal(30, d.GetProperty("daily").GetArrayLength());
        Assert.Equal(Day(Now.AddDays(-59)), d.GetProperty("period").GetProperty("previousFrom").GetString());

        // Ventiquattro mesi esatti sì, un giorno in più no; per tutte le rotte.
        var from = new DateOnly(_y - 2, 6, 16);
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.GetAsync($"/v1/admin/metrics?from={from:yyyy-MM-dd}&to={_y}-06-15")).StatusCode);
        foreach (var url in new[] { "/v1/admin/metrics", "/v1/admin/reviewers" })
        {
            var r = await admin.Client.GetAsync($"{url}?from={_y - 2}-06-15&to={_y}-06-15");
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal("period_too_long", (await J(r)).GetProperty("error").GetString());
        }
        foreach (var query in new[] { "from=ieri", $"from={_y}-06-10&to={_y}-06-01", $"from={_y}-13-40", "to=oggi" })
            Assert.Equal("invalid_period", (await J(await admin.Client.GetAsync($"/v1/admin/metrics?{query}"))).GetProperty("error").GetString());
        // Un `to` nel futuro vale oggi.
        var future = await J(await admin.Client.GetAsync($"/v1/admin/metrics?from={_y}-06-01&to={_y + 1}-01-01"));
        Assert.Equal(Day(Now), future.GetProperty("period").GetProperty("to").GetString());

        // Per persona (e «I tuoi numeri») l'inizio non può essere più indietro di 24 mesi da oggi, nemmeno con un periodo breve.
        var curator = await SignIn("cur", curator: true);
        Assert.Equal("period_out_of_range", (await J(await curator.Client.GetAsync($"/v1/review/me/numbers?from={_y - 3}-01-01&to={_y}-06-15"))).GetProperty("error").GetString());
        foreach (var url in new[] { "/v1/admin/reviewers", $"/v1/admin/reviewers/{curator.Id}", "/v1/review/me/numbers" })
        {
            var client = url.StartsWith("/v1/review") ? curator.Client : admin.Client;
            var r = await client.GetAsync($"{url}?from={_y - 3}-01-01&to={_y - 3}-01-31");
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Equal("period_out_of_range", (await J(r)).GetProperty("error").GetString());
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{url}?from={_y - 2}-06-16&to={_y}-06-15")).StatusCode);
        }
        // Il cruscotto senza nomi può guardare più indietro (ma non prima del 2020).
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.GetAsync($"/v1/admin/metrics?from={_y - 3}-01-01&to={_y - 3}-01-31")).StatusCode);
    }

    [Fact]
    public async Task LeDateAnomaleSonoUnErroreDelPeriodoMaiUn500()
    {
        var admin = await SignIn("adm", admin: true);
        foreach (var query in new[] { "from=0001-01-01&to=0001-01-02", "from=2019-12-31&to=2020-01-30", "to=0001-01-01", "to=2019-12-30", "from=9999-12-31", "from=9999-12-31&to=9999-12-31" })
            foreach (var url in new[] { "/v1/admin/metrics", "/v1/admin/reviewers" })
            {
                var r = await admin.Client.GetAsync($"{url}?{query}");
                Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
                Assert.Equal("invalid_period", (await J(r)).GetProperty("error").GetString());
            }
    }

    [Fact]
    public async Task ConSoloToIlPeriodoSonoTrentaGiorniFinoAQuelGiorno()
    {
        var admin = await SignIn("adm", admin: true);
        var to = Now.AddDays(-20);
        var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers?to={Day(to)}"));
        Assert.Equal(Day(to), d.GetProperty("period").GetProperty("to").GetString());
        Assert.Equal(Day(to.AddDays(-29)), d.GetProperty("period").GetProperty("from").GetString());
        Assert.Equal(30, d.GetProperty("period").GetProperty("days").GetInt32());
    }

    // ---- la regola delle decisioni ----------------------------------------------------------

    [Fact]
    public async Task UnaDecisioneAnnullataNonContaELeCorrezioniSiMisuranoDallOriginale()
    {
        var a = await Curator("ada");
        var at = Now.AddDays(-3);
        await Decided(a.Id, at, TimeSpan.FromHours(2), approve: true);                          // approvata, 2 ore
        await Decided(a.Id, at.AddHours(1), TimeSpan.FromHours(4), approve: false);             // rifiutata, 4 ore
        // Approvata e annullata subito: non conta. Rifatta dopo: quella conta (1 ora e 5 minuti).
        var p = await Decided(a.Id, at.AddHours(2), TimeSpan.FromHours(1), approve: true);
        await Event(p, a.Id, ProposalStatus.Approved, ProposalStatus.Pending, "annullata", at.AddHours(2).AddMinutes(3));
        await Event(p, a.Id, ProposalStatus.Pending, ProposalStatus.Approved, null, at.AddHours(2).AddMinutes(5));
        // Rifiutata e annullata, senza una nuova decisione: non conta.
        var q = await Decided(a.Id, at.AddHours(3), TimeSpan.FromHours(1), approve: false);
        await Event(q, a.Id, ProposalStatus.Rejected, ProposalStatus.Pending, "annullata", at.AddHours(3).AddMinutes(2));
        // Uno spostamento di significato e una forma messa da parte da un'altra approvazione non sono decisioni.
        var moved = await Proposal(await Unit(), at.AddDays(-1), ProposalStatus.Approved);
        await Event(moved, a.Id, ProposalStatus.Approved, ProposalStatus.Approved, "spostata:" + Guid.NewGuid(), at.AddHours(4));
        await Event(moved, a.Id, ProposalStatus.Approved, ProposalStatus.Superseded, "scelta:" + Guid.NewGuid(), at.AddHours(4));
        // «Corretta e approvata»: l'età è quella dell'originale (10 ore), non della proposta nuova, nata adesso.
        var unit = await Unit();
        var original = await Proposal(unit, at.AddHours(5) - TimeSpan.FromHours(10), ProposalStatus.Superseded);
        var corrected = await Proposal(unit, at.AddHours(5), ProposalStatus.Approved, author: a.Id, original: original);
        await Event(original, a.Id, ProposalStatus.Pending, ProposalStatus.Superseded, $"scelta:{corrected}", at.AddHours(5));
        await Event(corrected, a.Id, null, ProposalStatus.Approved, $"correzione:{original}", at.AddHours(5));
        // Correggere una forma già approvata non è una decisione: è un'altra attività.
        var unit2 = await Unit();
        var old = await Proposal(unit2, at.AddDays(-9), ProposalStatus.Superseded);
        var newer = await Proposal(unit2, at.AddHours(6), ProposalStatus.Approved, author: a.Id, original: old);
        await Event(old, a.Id, ProposalStatus.Approved, ProposalStatus.Superseded, $"scelta:{newer}", at.AddHours(6));
        await Event(newer, a.Id, null, ProposalStatus.Approved, $"correzione:{old}", at.AddHours(6));
        // Le righe senza persona (caricamenti) non sono di nessuno.
        await Event(await Proposal(await Unit(), at, ProposalStatus.Approved), null, null, ProposalStatus.Approved, null, at);

        var admin = await SignIn("adm", admin: true);
        var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{Window()}"));
        var t = d.GetProperty("decisions");
        Assert.Equal(4, t.GetProperty("total").GetInt32());
        Assert.Equal(2, t.GetProperty("approved").GetInt32());
        Assert.Equal(1, t.GetProperty("corrected").GetInt32());
        Assert.Equal(1, t.GetProperty("rejected").GetInt32());
        Assert.Equal(2, d.GetProperty("other").GetProperty("annulled").GetInt32());
        // Età in secondi: 3900, 7200, 14400, 36000 → mediana 10800, 90° percentile 29520 (interpolazione come percentile_cont).
        Assert.Equal(10800, t.GetProperty("medianAgeSeconds").GetInt64());
        Assert.Equal(29520, t.GetProperty("p90AgeSeconds").GetInt64());
        Assert.Equal(4, d.GetProperty("byType")[0].GetProperty("decisions").GetInt32());
        Assert.Equal("words", d.GetProperty("byType")[0].GetProperty("key").GetString());
        Assert.Equal(_lang, d.GetProperty("byLanguage")[0].GetProperty("key").GetString());
        Assert.Equal(1, d.GetProperty("care").GetProperty("rejectionsWithReadyReason").GetInt32());
        Assert.Equal(12, d.GetProperty("weeks").GetArrayLength());
        // I giorni attivi: tutte le decisioni cadono nello stesso giorno di Roma.
        Assert.Equal(1, d.GetProperty("activeDays").GetInt32());
    }

    [Fact]
    public async Task IlConfrontoUsaIlPeriodoDiPariDurataPrima()
    {
        var a = await Curator("ada");
        // Periodo: 10 giorni fino a oggi. Prima: i 10 giorni precedenti.
        for (var i = 0; i < 6; i++) await Decided(a.Id, Now.AddDays(-2).AddMinutes(i), TimeSpan.FromHours(1), approve: true);
        for (var i = 0; i < 4; i++) await Decided(a.Id, Now.AddDays(-12).AddMinutes(i), TimeSpan.FromHours(3), approve: true);
        await Decided(a.Id, Now.AddDays(-25), TimeSpan.FromHours(3), approve: true);            // prima ancora: fuori da tutti e due

        var admin = await SignIn("adm", admin: true);
        var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{Window(10)}"));
        var t = d.GetProperty("decisions");
        Assert.Equal(6, t.GetProperty("total").GetInt32());
        Assert.Equal(4, t.GetProperty("previousTotal").GetInt32());
        Assert.Equal(50.0, t.GetProperty("changePercent").GetDouble());
        Assert.Equal(3600, t.GetProperty("medianAgeSeconds").GetInt64());
        Assert.Equal(3 * 3600, t.GetProperty("previousMedianAgeSeconds").GetInt64());
        var m = await J(await admin.Client.GetAsync($"/v1/admin/metrics?{Window(10)}"));
        var e = m.GetProperty("decisions").GetProperty("total");
        Assert.Equal(6, e.GetProperty("value").GetInt64());
        Assert.Equal(4, e.GetProperty("previous").GetInt64());
        Assert.Equal(50.0, e.GetProperty("changePercent").GetDouble());
        Assert.Equal(3 * 3600, m.GetProperty("reviewTime").GetProperty("median").GetProperty("previous").GetInt64());
    }

    // ---- fase 0 ------------------------------------------------------------------------------

    [Fact]
    public async Task LaFaseZeroContaIscrizioniInviApprovazioniTempiCodaESegnalazioni()
    {
        var admin = await SignIn("adm", admin: true);
        var p1 = await SignIn("uno");
        var p2 = await SignIn("due");
        var a = await Curator("ada");
        var b = await Curator("bea");
        var author = (await Curator("aut")).Id;

        // Invii: due parole (una di una persona, una importata che non conta), un modo di dire; le correzioni dei curatori non sono invii.
        var w = await Proposal(await Unit(), Now.AddDays(-5), author: author);
        await Proposal(await Unit(), Now.AddDays(-5), author: author, origin: ProposalOrigin.Import);
        await Proposal(await Unit(PhraseProjects.SayingsId), Now.AddDays(-4), author: p1.Id);
        await Proposal(await Unit(), Now.AddDays(-4), ProposalStatus.Approved, author: a.Id, original: w);
        // Approvazioni e rifiuti con i loro tempi (ore: 2, 4, 6).
        await Decided(a.Id, Now.AddDays(-3), TimeSpan.FromHours(2), true);
        await Decided(b.Id, Now.AddDays(-3), TimeSpan.FromHours(4), true, await Unit(PhraseProjects.SayingsId));
        await Decided(a.Id, Now.AddDays(-2), TimeSpan.FromHours(6), false);
        // La coda: una proposta di dieci giorni fa e una di ieri, nella lingua di prova.
        await Proposal(await Unit(), Now.AddDays(-10));
        await Proposal(await Unit(), Now.AddDays(-1));
        // Voci, segnalazioni, parole saltate.
        var unit = await Unit();
        var form = await Proposal(unit, Now.AddDays(-6), ProposalStatus.Approved, author: author);
        await using (var db = _pg.NewDb())
        {
            db.Recordings.Add(new Recording { Id = Guid.NewGuid(), ProposalId = form, SubmittedProposalId = form, AuthorId = p2.Id, Status = RecordingStatus.Approved, ConsentVersion = "1", ConsentAt = Now, DurationMs = 4000, CreatedAt = Now.AddDays(-4), DecidedById = a.Id, DecidedAt = Now.AddDays(-3) });
            db.Recordings.Add(new Recording { Id = Guid.NewGuid(), ProposalId = form, SubmittedProposalId = form, AuthorId = p2.Id, Status = RecordingStatus.Rejected, ConsentVersion = "1", ConsentAt = Now, DurationMs = 2000, CreatedAt = Now.AddDays(-4), DecidedById = a.Id, DecidedAt = Now.AddDays(-3) });
            db.Reports.Add(new Report { Id = Guid.NewGuid(), ProposalId = form, ReporterId = p1.Id, Reason = "spelling", CreatedAt = Now.AddDays(-4), ClosedAt = Now.AddDays(-3), ClosedById = a.Id, Outcome = "kept" });
            db.Reports.Add(new Report { Id = Guid.NewGuid(), ProposalId = form, ReporterId = p2.Id, Reason = "spelling", CreatedAt = Now.AddDays(-1) });
            db.Skips.Add(new Skip { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = _lang, UserId = p1.Id, SkippedAt = Now.AddDays(-2) });
            db.Skips.Add(new Skip { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = _lang, UserId = p2.Id, SkippedAt = Now.AddDays(-2) });
            db.Skips.Add(new Skip { Id = Guid.NewGuid(), UnitId = await Unit(), LanguageCode = _lang, UserId = p2.Id, SkippedAt = Now.AddDays(-2) });
            await db.SaveChangesAsync();
        }

        var res = await admin.Client.GetAsync($"/v1/admin/metrics?{Window()}");
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
        var m = await J(res);
        Assert.Equal(3, m.GetProperty("registrations").GetProperty("value").GetInt64());     // l'amministratore e due persone; i curatori finti hanno `CreatedAt` di prima
        Assert.Equal(3, m.GetProperty("confirmations").GetProperty("value").GetInt64());
        var subs = m.GetProperty("submissions");
        Assert.Equal(8, subs.GetProperty("total").GetProperty("value").GetInt64());      // la parola, il modo di dire, le tre decise, le due in coda, `form`: non l'importata né la correzione
        long Of(JsonElement list, string type) => list.EnumerateArray().Single(x => x.GetProperty("type").GetString() == type).GetProperty("value").GetInt64();
        Assert.Equal(2, Of(subs.GetProperty("byType"), "phrases"));
        Assert.Equal(6, Of(subs.GetProperty("byType"), "words"));
        var dec = m.GetProperty("decisions");
        Assert.Equal(2, dec.GetProperty("total").GetProperty("value").GetInt64());
        Assert.Equal(1, dec.GetProperty("rejected").GetProperty("value").GetInt64());
        Assert.Equal(1, Of(dec.GetProperty("byType"), "phrases"));
        Assert.Equal(4 * 3600, m.GetProperty("reviewTime").GetProperty("median").GetProperty("value").GetInt64());
        // La lingua di prova: due curatori, due in coda, una da più di 7 giorni (la più vecchia di dieci giorni fa).
        var l = m.GetProperty("languages").EnumerateArray().Single(x => x.GetProperty("code").GetString() == _lang);
        Assert.Equal(3, l.GetProperty("curators").GetInt32());        // a, b e l'autore di prova
        Assert.Equal(3, l.GetProperty("decisions").GetInt64());
        Assert.Equal(5, l.GetProperty("pending").GetInt64());        // le tre proposte di persone e importate ancora da decidere, più le due in coda
        Assert.Equal(1, l.GetProperty("pendingOverSevenDays").GetInt64());
        Assert.Equal(Now.AddDays(-10), l.GetProperty("oldestOverSevenDaysAt").GetDateTimeOffset());
        // Contributori: l'autore finto, una persona che ha mandato la frase, e chi ha mandato le voci; nuovi tutti e tre.
        Assert.Equal(3, m.GetProperty("contributors").GetProperty("active").GetProperty("value").GetInt64());
        Assert.Equal(3, m.GetProperty("contributors").GetProperty("new").GetProperty("value").GetInt64());
        var v = m.GetProperty("voices");
        Assert.Equal(2, v.GetProperty("submitted").GetProperty("value").GetInt64());
        Assert.Equal(1, v.GetProperty("approved").GetProperty("value").GetInt64());
        Assert.Equal(1, v.GetProperty("rejected").GetProperty("value").GetInt64());
        Assert.Equal(4, v.GetProperty("approvedSeconds").GetProperty("value").GetInt64());
        var r = m.GetProperty("reports");
        Assert.Equal(2, r.GetProperty("opened").GetProperty("value").GetInt64());
        Assert.Equal(1, r.GetProperty("closedKept").GetProperty("value").GetInt64());
        Assert.Equal(86400, r.GetProperty("medianCloseSeconds").GetProperty("value").GetInt64());
        Assert.True(r.GetProperty("openNow").GetInt64() >= 1);
        // Parole saltate: il totale conta tutte, l'elenco solo quelle saltate da almeno due persone.
        var sk = m.GetProperty("skippedWords");
        Assert.Equal(3, sk.GetProperty("total").GetProperty("value").GetInt64());
        Assert.Equal(1, sk.GetProperty("top").GetArrayLength());
        Assert.Equal(2, sk.GetProperty("top")[0].GetProperty("people").GetInt64());
        // La serie ha un giorno per ogni giorno e somma ai totali.
        var daily = m.GetProperty("daily").EnumerateArray().ToList();
        Assert.Equal(30, daily.Count);
        Assert.Equal(3, daily.Sum(x => x.GetProperty("registrations").GetInt64()));
        Assert.Equal(2, daily.Sum(x => x.GetProperty("approvals").GetInt64()));
        Assert.Equal(1, daily.Sum(x => x.GetProperty("rejections").GetInt64()));
        // Nessuna email e nessun nome nelle risposte del cruscotto generale.
        var body = m.GetRawText();
        Assert.DoesNotContain("@esempio.it", body);
        Assert.DoesNotContain(p1.Nick, body);
        Assert.DoesNotContain(a.Nick, body);
    }

    // ---- i revisori ---------------------------------------------------------------------------

    [Fact]
    public async Task ElencoInOrdineAlfabeticoEDaGuardare()
    {
        var admin = await SignIn("adm", admin: true);
        var zeta = await Curator("zeta");
        var alfa = await Curator("alfa");
        var inattivo = await Curator("fermo", since: Now.AddDays(-400));
        var nuovo = await Curator("nuovo", since: Now.AddDays(-5));            // curatore da pochi giorni, mai deciso: non è fermo
        for (var i = 0; i < 3; i++) await Decided(zeta.Id, Now.AddDays(-2).AddMinutes(i), TimeSpan.FromHours(1), true);
        await Decided(alfa.Id, Now.AddDays(-1), TimeSpan.FromHours(1), false, reason: "Grafia");
        await Decided(inattivo.Id, Now.AddDays(-44), TimeSpan.FromHours(1), true);
        // Troppo lavoro: 31 in attesa per due curatori attivi non basta, una più vecchia di 7 giorni sì.
        await Proposal(await Unit(), Now.AddDays(-9));

        var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers?{Window()}"));
        var names = d.GetProperty("reviewers").EnumerateArray().Select(x => x.GetProperty("person").GetProperty("displayName").GetString()!).ToList();
        Assert.Equal(names.Order(StringComparer.CurrentCultureIgnoreCase).ToList(), names);          // mai per numero di decisioni
        Assert.Contains(names, n => n == alfa.Nick) ;
        Assert.DoesNotContain("@esempio.it", d.GetRawText());
        var inactive = d.GetProperty("attention").GetProperty("inactive").EnumerateArray().ToList();
        Assert.Single(inactive, x => x.GetProperty("userId").GetGuid() == inattivo.Id);
        Assert.DoesNotContain(inactive, x => x.GetProperty("userId").GetGuid() == nuovo.Id);
        Assert.DoesNotContain(inactive, x => x.GetProperty("userId").GetGuid() == zeta.Id);
        var fermo = inactive.Single(x => x.GetProperty("userId").GetGuid() == inattivo.Id);
        Assert.Equal(44, fermo.GetProperty("daysSince").GetInt64());
        Assert.Equal(2, fermo.GetProperty("languages")[0].GetProperty("otherActiveCurators").GetInt64());      // zeta e alfa
        var over = d.GetProperty("attention").GetProperty("overloaded").EnumerateArray().Single(x => x.GetProperty("code").GetString() == _lang);
        Assert.True(over.GetProperty("oldestOverSevenDays").GetBoolean());
        Assert.False(over.GetProperty("tooMuchWork").GetBoolean());
        Assert.Equal(2, over.GetProperty("activeCurators").GetInt64());
        // Le barrette: dodici settimane per persona, il totale dello staff a parte.
        Assert.Equal(12, d.GetProperty("staffWeeks").GetArrayLength());
        var row = d.GetProperty("reviewers").EnumerateArray().Single(x => x.GetProperty("person").GetProperty("userId").GetGuid() == zeta.Id);
        Assert.Equal(12, row.GetProperty("weeks").GetArrayLength());
        Assert.Equal(3, row.GetProperty("decisions").GetProperty("total").GetInt32());
        Assert.Equal(1, row.GetProperty("activeDays").GetInt32());
        var summary = d.GetProperty("summary");
        Assert.True(summary.GetProperty("decisions").GetProperty("value").GetInt64() >= 4);
    }

    [Fact]
    public async Task UnaPersonaCheHaLasciatoLoStaffNonHaNome()
    {
        var admin = await SignIn("adm", admin: true);
        var gone = await Curator("gone");
        await Decided(gone.Id, Now.AddDays(-2), TimeSpan.FromHours(1), true);
        // L'account cancellato: email anonima, niente soprannome, niente ruolo.
        await using (var db = _pg.NewDb())
        {
            await db.Users.Where(u => u.Id == gone.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Email, $"anonimo-{gone.Id:N}@anonimo.invalid").SetProperty(u => u.Nickname, (string?)null));
            await db.Curators.Where(c => c.UserId == gone.Id).ExecuteDeleteAsync();
        }
        var list = await J(await admin.Client.GetAsync($"/v1/admin/reviewers?{Window()}"));
        var row = list.GetProperty("reviewers").EnumerateArray().Single(x => x.GetProperty("person").GetProperty("userId").GetGuid() == gone.Id).GetProperty("person");
        Assert.True(row.GetProperty("left").GetBoolean());
        Assert.Equal("una persona che ha lasciato lo staff", row.GetProperty("displayName").GetString());
        Assert.DoesNotContain(gone.Nick, list.GetRawText());
        var detail = await admin.Client.GetAsync($"/v1/admin/reviewers/{gone.Id}?{Window()}");
        var text = await detail.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.DoesNotContain(gone.Nick, text);
        Assert.DoesNotContain("@", text);
        Assert.Equal("una persona che ha lasciato lo staff", JsonDocument.Parse(text).RootElement.GetProperty("person").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task LeApprovazioniCambiateDopoDaUnAltraPersona()
    {
        var admin = await SignIn("adm", admin: true);
        var a = await Curator("ada");
        var b = await Curator("bea");
        var at = Now.AddDays(-6);
        // Corretta dopo da b.
        var unit1 = await Unit();
        var f1 = await Decided(a.Id, at, TimeSpan.FromHours(2), true, unit1);
        await SetStatus(f1, ProposalStatus.Superseded);
        var f1b = await Proposal(unit1, at.AddDays(1), ProposalStatus.Approved, author: b.Id, original: f1);
        await Event(f1, b.Id, ProposalStatus.Approved, ProposalStatus.Superseded, $"scelta:{f1b}", at.AddDays(1));
        await Event(f1b, b.Id, null, ProposalStatus.Approved, $"correzione:{f1}", at.AddDays(1));
        // Tolta dopo da b, con un motivo.
        var f2 = await Decided(a.Id, at.AddHours(1), TimeSpan.FromHours(2), true);
        await Event(f2, b.Id, ProposalStatus.Approved, ProposalStatus.Removed, "Non si dice in questo paese.", at.AddDays(2));
        // Corretta da lei stessa: non conta. Cambiata e subito annullata dall'altra persona: non conta.
        var unit3 = await Unit();
        var f3 = await Decided(a.Id, at.AddHours(2), TimeSpan.FromHours(2), true, unit3);
        await SetStatus(f3, ProposalStatus.Superseded);
        var f3b = await Proposal(unit3, at.AddDays(1), ProposalStatus.Approved, author: a.Id, original: f3);
        await Event(f3, a.Id, ProposalStatus.Approved, ProposalStatus.Superseded, $"scelta:{f3b}", at.AddDays(1));
        var f4 = await Decided(a.Id, at.AddHours(3), TimeSpan.FromHours(2), true);
        await Event(f4, b.Id, ProposalStatus.Approved, ProposalStatus.Removed, "Sbagliata.", at.AddDays(1));
        await Event(f4, b.Id, ProposalStatus.Removed, ProposalStatus.Approved, "annullata", at.AddDays(1).AddMinutes(2));

        var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{Window()}"));
        var ch = d.GetProperty("changedAfter");
        Assert.Equal(2, ch.GetProperty("count").GetInt64());
        Assert.Equal(4, ch.GetProperty("approvals").GetInt64());
        Assert.Equal(50.0, ch.GetProperty("percent").GetDouble());
        var items = ch.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(new[] { "removed", "corrected" }, items.Select(i => i.GetProperty("change").GetString()).ToArray());      // dal più recente
        Assert.All(items, i => Assert.Equal(b.Nick, i.GetProperty("changedBy").GetString()));
        Assert.Equal("Non si dice in questo paese.", items[0].GetProperty("reason").GetString());
    }

    [Fact]
    public async Task IProprieNumeriNonContengonoNienteDegliAltri()
    {
        var me = await SignIn("io", curator: true);
        var other = await Curator("altro");
        for (var i = 0; i < 3; i++) await Decided(me.Id, Now.AddDays(-2).AddMinutes(i), TimeSpan.FromHours(2), true);
        for (var i = 0; i < 5; i++) await Decided(other.Id, Now.AddDays(-2).AddMinutes(i), TimeSpan.FromHours(9), true);
        // Una mia approvazione corretta dopo dall'altro.
        var unit = await Unit();
        var mine = await Decided(me.Id, Now.AddDays(-4), TimeSpan.FromHours(1), true, unit);
        await SetStatus(mine, ProposalStatus.Superseded);
        var fixedForm = await Proposal(unit, Now.AddDays(-3), ProposalStatus.Approved, author: other.Id, original: mine);
        await Event(mine, other.Id, ProposalStatus.Approved, ProposalStatus.Superseded, $"scelta:{fixedForm}", Now.AddDays(-3));
        await Event(fixedForm, other.Id, null, ProposalStatus.Approved, $"correzione:{mine}", Now.AddDays(-3));
        await Proposal(await Unit(), Now.AddDays(-8));

        var res = await me.Client.GetAsync($"/v1/review/me/numbers?{Window()}");
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());
        var text = await res.Content.ReadAsStringAsync();
        var d = JsonDocument.Parse(text).RootElement;
        Assert.Equal(4, d.GetProperty("decisions").GetProperty("total").GetInt32());                 // le mie, non le 5 dell'altro
        Assert.Equal(2, d.GetProperty("activeDays").GetInt32());          // due giorni diversi
        Assert.Equal(1, d.GetProperty("changedAfter").GetProperty("count").GetInt64());
        Assert.Equal("corrected", d.GetProperty("changedAfter").GetProperty("items")[0].GetProperty("change").GetString());
        // I totali della lingua senza nomi: tutto lo staff decide 9 volte in quel periodo, in coda ce n'è una.
        var l = d.GetProperty("languages")[0];
        Assert.Equal(_lang, l.GetProperty("code").GetString());
        Assert.Equal(1, l.GetProperty("pending").GetInt64());
        Assert.Equal(2, l.GetProperty("curators").GetInt64());
        // Con due curatori il totale dello staff non si dà: togliendo le proprie si leggerebbero le decisioni dell'altro.
        Assert.Equal(JsonValueKind.Null, l.GetProperty("decisionsByStaff").ValueKind);
        // Niente di un'altra persona, in nessuna forma.
        Assert.DoesNotContain(other.Nick, text);
        Assert.DoesNotContain(other.Email, text);
        Assert.DoesNotContain(other.Id.ToString(), text);
        Assert.DoesNotContain(me.Email, text);
        Assert.DoesNotContain("@", text);
        Assert.DoesNotContain("changedBy", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reviewers", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task IlRiepilogoDellaRevisioneNonContaGliAnnullamenti()
    {
        var me = await SignIn("io", curator: true);
        var p1 = await Decided(me.Id, Now.AddHours(-3), TimeSpan.FromHours(1), true);
        var p2 = await Decided(me.Id, Now.AddHours(-2), TimeSpan.FromHours(1), false);
        await Event(p2, me.Id, ProposalStatus.Rejected, ProposalStatus.Pending, "annullata", Now.AddHours(-2).AddMinutes(1));
        await Decided(me.Id, Now.AddHours(-1), TimeSpan.FromHours(1), true);
        var s = await J(await me.Client.GetAsync("/v1/review/summary"));
        Assert.Equal(2, s.GetProperty("decidedToday").GetInt32());
        Assert.NotEqual(Guid.Empty, p1);
    }

    // ---- le rotte vere: «Annulla», correzioni, riepilogo ------------------------------------

    private static async Task Ok(Task<HttpResponseMessage> call, string what)
    {
        var r = await call;
        Assert.True(r.IsSuccessStatusCode, $"{what}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task ConLeRotteVereGliAnnullamentiEleCorrezioniAnnullateNonContano()
    {
        var admin = await SignIn("adm", admin: true);
        var cur = await SignIn("cur", curator: true);           // l'unico curatore della lingua: può decidere anche le proprie proposte
        var t0 = Now;
        var p1 = await Proposal(await Unit(), t0.AddHours(-6));
        var p2 = await Proposal(await Unit(), t0.AddHours(-6));
        var p3 = await Proposal(await Unit(), t0.AddHours(-6));
        var own1 = await Proposal(await Unit(), t0.AddHours(-6), author: cur.Id);
        var own2 = await Proposal(await Unit(), t0.AddHours(-6), author: cur.Id);
        var ready = $"La grafia non segue le regole del lingua {_lang}.";
        void At(int minutes) => _clock.Now = t0.AddHours(-3).AddMinutes(minutes);

        At(0); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{p1}/approve", new { }), "approva p1");
        At(2); await Ok(cur.Client.PostAsync($"/v1/proposals/{p1}/undo", null), "annulla p1");
        At(5); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{p1}/approve", new { }), "riapprova p1");
        At(10); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{p2}/reject", new { reason = ready }), "rifiuta p2");
        At(12); await Ok(cur.Client.PostAsync($"/v1/proposals/{p2}/undo", null), "annulla p2");
        // Una proposta propria decisa e annullata: non è «deciso da sé». Un'altra, tenuta: sì.
        At(20); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{own1}/approve", new { }), "approva own1");
        At(22); await Ok(cur.Client.PostAsync($"/v1/proposals/{own1}/undo", null), "annulla own1");
        At(30); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{own2}/approve", new { }), "approva own2");
        // Una correzione di grafia su una forma già approvata, poi annullata; e una tenuta (su p1).
        At(40); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{p3}/approve", new { }), "approva p3");
        At(41); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{p3}/correct", new { text = "tuttaaltra" }), "correggi p3");
        Guid corrected;
        await using (var db = _pg.NewDb()) corrected = await db.Proposals.Where(x => x.OriginalProposalId == p3).Select(x => x.Id).SingleAsync();
        At(43); await Ok(cur.Client.PostAsync($"/v1/proposals/{corrected}/undo", null), "annulla la correzione");
        At(50); await Ok(cur.Client.PostAsJsonAsync($"/v1/proposals/{p1}/correct", new { text = "piuscritta" }), "correggi p1");
        _clock.Now = t0;

        var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{cur.Id}?{Window()}"));
        var t = d.GetProperty("decisions");
        Assert.Equal(3, t.GetProperty("total").GetInt32());                  // p1, own2 e p3 (le correzioni di una forma approvata non sono decisioni); own1 e p2 no
        Assert.Equal(0, t.GetProperty("rejected").GetInt32());
        Assert.Equal(1, d.GetProperty("care").GetProperty("selfDecided").GetInt32());     // own2: l'altra è stata annullata
        Assert.Equal(1, d.GetProperty("other").GetProperty("formsCorrected").GetInt32());   // la correzione di p1: l'altra è stata annullata
        Assert.Equal(3, d.GetProperty("other").GetProperty("annulled").GetInt32());        // p1, p2, own1
        // Il numero del giorno è uno solo, in tutta l'API.
        var summary = await J(await cur.Client.GetAsync("/v1/review/summary"));
        var queue = await J(await cur.Client.GetAsync($"/v1/review?language={_lang}"));
        Assert.Equal(3, summary.GetProperty("decidedToday").GetInt32());
        Assert.Equal(3, queue.GetProperty("decidedToday").GetInt32());
    }

    [Fact]
    public async Task IMotiviProntiSiConfrontanoSoloConQuelliDellaLinguaDellaDecisione()
    {
        var admin = await SignIn("adm", admin: true);
        var a = await Curator("ada");
        await Decided(a.Id, Now.AddDays(-3), TimeSpan.FromHours(1), false, reason: $"La grafia non segue le regole del lingua {_lang}.");             // pronto della sua lingua
        await Decided(a.Id, Now.AddDays(-3).AddMinutes(1), TimeSpan.FromHours(1), false, reason: "La grafia non segue le regole del lingua altra.");     // pronto di un'altra lingua: scritto a mano
        await Decided(a.Id, Now.AddDays(-3).AddMinutes(2), TimeSpan.FromHours(1), false, reason: "Non la dicono così.");
        var care = (await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{Window()}"))).GetProperty("care");
        Assert.Equal(1, care.GetProperty("rejectionsWithReadyReason").GetInt32());
        Assert.Equal(2, care.GetProperty("rejectionsWithWrittenReason").GetInt32());
    }

    [Fact]
    public async Task LeVociAggiunteAUnaFormaCheCeraGiaNonSonoNelDenominatoreDelleCambiateDopo()
    {
        var admin = await SignIn("adm", admin: true);
        var a = await Curator("ada");
        await Decided(a.Id, Now.AddDays(-3), TimeSpan.FromHours(1), true);
        // Una voce aggiunta a una forma che c'era già: conta come approvazione, ma nessuno può «cambiarla dopo».
        var voice = await Proposal(await Unit(), Now.AddDays(-3).AddHours(-1), ProposalStatus.Superseded);
        await Event(voice, a.Id, ProposalStatus.Pending, ProposalStatus.Superseded, $"voce:{Guid.NewGuid()}", Now.AddDays(-3).AddHours(1));
        var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{Window()}"));
        Assert.Equal(2, d.GetProperty("decisions").GetProperty("total").GetInt32());
        Assert.Equal(1, d.GetProperty("changedAfter").GetProperty("approvals").GetInt64());
    }

    // ---- la storia non cambia -------------------------------------------------------------------

    [Fact]
    public async Task UnaDecisioneDiCulturaRestaDiChiLHaPresaAncheSePoiUnAltroLaToglie()
    {
        var admin = await SignIn("adm", admin: true);
        var a = await Curator("ada");
        var b = await Curator("bea");
        var id = "prova-" + Guid.NewGuid().ToString("N");
        var approvedAt = Now.AddDays(-100);
        var removedAt = Now.AddDays(-10);
        await using (var db = _pg.NewDb())
        {
            db.CultureItems.Add(new CultureItem
            {
                Id = id, LanguageCode = _lang, Title = "Prova", SourceFile = "contributo", RightsConsentAt = approvedAt, RightsConsentVersion = "1", License = "CC BY-SA 4.0", Status = CultureStatus.Removed, Active = false, SubmittedAt = approvedAt.AddHours(-5),
                DecidedBy = b.Id, DecidedAt = removedAt, DecisionNote = "Non doveva esserci.",
            });
            db.Record(approvedAt, a.Id, StaffActionKinds.CultureApproved, language: _lang, detail: "Prova");
            db.Record(removedAt, b.Id, StaffActionKinds.CultureRemoved, language: _lang, detail: "Prova", reason: "Non doveva esserci.");
            await db.SaveChangesAsync();
        }
        try
        {
            var forA = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{Window(200)}"));
            Assert.Equal(1, forA.GetProperty("decisions").GetProperty("total").GetInt32());
            Assert.Equal("culture", forA.GetProperty("byType")[0].GetProperty("key").GetString());
            // Il giorno è quello dell'approvazione, non quello della rimozione.
            var narrow = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?from={Day(removedAt.AddDays(-5))}&to={Day(Now)}"));
            Assert.Equal(0, narrow.GetProperty("decisions").GetProperty("total").GetInt32());
            var forB = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{b.Id}?{Window(200)}"));
            Assert.Equal(0, forB.GetProperty("decisions").GetProperty("total").GetInt32());
        }
        finally { await using var db = _pg.NewDb(); await db.CultureItems.Where(i => i.Id == id).ExecuteDeleteAsync(); }
    }

    [Fact]
    public async Task UnaDecisioneDiCulturaSenzaRigaNelRegistroSiLeggeDalloStatoDellElemento()
    {
        var admin = await SignIn("adm", admin: true);
        var a = await Curator("ada");
        var id = "prova-" + Guid.NewGuid().ToString("N");
        await using (var db = _pg.NewDb())
        {
            db.CultureItems.Add(new CultureItem { Id = id, LanguageCode = _lang, Title = "Prova", SourceFile = "contributo", RightsConsentAt = Now.AddDays(-4), RightsConsentVersion = "1", License = "CC BY-SA 4.0", Status = CultureStatus.Rejected, Active = false, SubmittedAt = Now.AddDays(-4), DecidedBy = a.Id, DecidedAt = Now.AddDays(-3), DecisionNote = "No." });
            await db.SaveChangesAsync();
        }
        try
        {
            var d = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{Window()}"));
            Assert.Equal(1, d.GetProperty("decisions").GetProperty("rejected").GetInt32());
            Assert.Equal(86400, d.GetProperty("decisions").GetProperty("medianAgeSeconds").GetInt64());
        }
        finally { await using var db = _pg.NewDb(); await db.CultureItems.Where(i => i.Id == id).ExecuteDeleteAsync(); }
    }

    // ---- periodi nel passato ---------------------------------------------------------------------------

    [Fact]
    public async Task SettimaneUltimaDecisioneEDaGuardareNonDipendonoDalPeriodoNelPassato()
    {
        var admin = await SignIn("adm", admin: true);
        var me = await SignIn("io", curator: true);
        var a = await Curator("ada");
        var b = await Curator("bea");
        await Decided(a.Id, Now.AddDays(-100), TimeSpan.FromHours(1), true);             // dentro il periodo scelto
        await Decided(a.Id, Now.AddDays(-5), TimeSpan.FromHours(1), true);              // dopo il periodo: conta per le settimane e per l'ultima decisione
        await Decided(me.Id, Now.AddDays(-100), TimeSpan.FromHours(1), true);
        await Decided(me.Id, Now.AddDays(-5), TimeSpan.FromHours(1), true);
        await Proposal(await Unit(), Now.AddDays(-3));                                    // una in coda, giovane
        var past = $"from={Day(Now.AddDays(-120))}&to={Day(Now.AddDays(-90))}";

        var list = await J(await admin.Client.GetAsync($"/v1/admin/reviewers?{past}"));
        var rowA = list.GetProperty("reviewers").EnumerateArray().Single(x => x.GetProperty("person").GetProperty("userId").GetGuid() == a.Id);
        Assert.Equal(1, rowA.GetProperty("decisions").GetProperty("total").GetInt32());
        Assert.Equal(Now.AddDays(-5), rowA.GetProperty("lastDecisionAt").GetDateTimeOffset());
        Assert.Equal(1, rowA.GetProperty("weeks").EnumerateArray().Sum(w => w.GetProperty("decisions").GetInt64()));
        Assert.Equal(12, rowA.GetProperty("weeks").GetArrayLength());
        var attention = list.GetProperty("attention");
        var inactive = attention.GetProperty("inactive").EnumerateArray().Select(x => x.GetProperty("userId").GetGuid()).ToList();
        Assert.DoesNotContain(a.Id, inactive);              // ha deciso cinque giorni fa
        Assert.Contains(b.Id, inactive);                    // curatore da 200 giorni e mai una decisione
        Assert.Equal(2, attention.GetProperty("inactive").EnumerateArray().Single(x => x.GetProperty("userId").GetGuid() == b.Id).GetProperty("languages")[0].GetProperty("otherActiveCurators").GetInt64());
        Assert.True(list.GetProperty("staffWeeks").EnumerateArray().Sum(w => w.GetProperty("decisions").GetInt64()) >= 2);

        var detail = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?{past}"));
        Assert.Equal(Now.AddDays(-5), detail.GetProperty("lastDecisionAt").GetDateTimeOffset());
        Assert.Equal(Now.AddDays(-5), detail.GetProperty("lastActivityAt").GetDateTimeOffset());
        Assert.Equal(1, detail.GetProperty("weeks").EnumerateArray().Sum(w => w.GetProperty("decisions").GetInt64()));

        var mine = await J(await me.Client.GetAsync($"/v1/review/me/numbers?{past}"));
        Assert.Equal(1, mine.GetProperty("decisions").GetProperty("total").GetInt32());
        Assert.Equal(Now.AddDays(-5), mine.GetProperty("lastDecisionAt").GetDateTimeOffset());
        Assert.Equal(1, mine.GetProperty("weeks").EnumerateArray().Sum(w => w.GetProperty("decisions").GetInt64()));
    }

    // ---- lingue e curatori ---------------------------------------------------------------------------

    [Fact]
    public async Task UnaLinguaConSoliCuratoriSospesiSiVedeFraQuelleSenzaCuratoreERestaNellaCoda()
    {
        var admin = await SignIn("adm", admin: true);
        await Proposal(await Unit(), Now.AddDays(-2));
        await Proposal(await Unit(), Now.AddDays(-1));
        var before = await J(await admin.Client.GetAsync($"/v1/admin/reviewers?{Window()}"));
        Assert.Equal(2, before.GetProperty("languagesWithoutCurator").EnumerateArray().Single(x => x.GetProperty("code").GetString() == _lang).GetProperty("pending").GetInt64());
        var queueBefore = before.GetProperty("summary").GetProperty("pendingNow").GetInt64();

        var s = await Curator("sosp");
        await using (var db = _pg.NewDb()) await db.Users.Where(u => u.Id == s.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsSuspended, true));
        var after = await J(await admin.Client.GetAsync($"/v1/admin/reviewers?{Window()}"));
        var row = after.GetProperty("languagesWithoutCurator").EnumerateArray().Single(x => x.GetProperty("code").GetString() == _lang);
        Assert.Equal(2, row.GetProperty("pending").GetInt64());
        Assert.Equal(queueBefore + 2, after.GetProperty("summary").GetProperty("pendingNow").GetInt64());      // la coda non perde le proposte della lingua
        Assert.Equal(before.GetProperty("summary").GetProperty("totalReviewers").GetInt64(), after.GetProperty("summary").GetProperty("totalReviewers").GetInt64());
    }

    [Fact]
    public async Task ICuratoriAttiviNonSuperanoMaiQuelliDiAdesso()
    {
        var admin = await SignIn("adm", admin: true);
        var baseline = (await J(await admin.Client.GetAsync($"/v1/admin/reviewers?{Window()}"))).GetProperty("summary");        // il database ha anche i curatori di altri test
        var a = await Curator("ada");
        var gone = await Curator("gone");
        var s = await Curator("sosp");
        await using (var db = _pg.NewDb())
        {
            await db.Users.Where(u => u.Id == s.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsSuspended, true));
            await db.Curators.Where(c => c.UserId == gone.Id).ExecuteDeleteAsync();         // ha lasciato lo staff: le sue decisioni restano
        }
        foreach (var who in new[] { a.Id, gone.Id, s.Id }) await Decided(who, Now.AddDays(-2), TimeSpan.FromHours(1), true);
        var summary = (await J(await admin.Client.GetAsync($"/v1/admin/reviewers?{Window()}"))).GetProperty("summary");
        Assert.Equal(baseline.GetProperty("totalReviewers").GetInt64() + 1, summary.GetProperty("totalReviewers").GetInt64());      // solo chi è curatore adesso e non è sospeso
        Assert.Equal(1, summary.GetProperty("activeReviewers").GetInt64());                 // fra questi, chi ha deciso
        Assert.True(summary.GetProperty("activeReviewers").GetInt64() <= summary.GetProperty("totalReviewers").GetInt64());
        Assert.True(summary.GetProperty("decisions").GetProperty("value").GetInt64() >= 3);        // le decisioni dello staff restano tutte
    }

    [Fact]
    public async Task ConTreCuratoriIlTotaleDelloStaffEEsatto()
    {
        var me = await SignIn("io", curator: true);
        var x = await Curator("x");
        var y = await Curator("y");
        for (var i = 0; i < 2; i++) await Decided(me.Id, Now.AddDays(-2).AddMinutes(i), TimeSpan.FromHours(2), true);
        for (var i = 0; i < 3; i++) await Decided(x.Id, Now.AddDays(-2).AddMinutes(i), TimeSpan.FromHours(2), true);
        await Decided(y.Id, Now.AddDays(-2), TimeSpan.FromHours(2), false);
        var l = (await J(await me.Client.GetAsync($"/v1/review/me/numbers?{Window()}"))).GetProperty("languages")[0];
        Assert.Equal(3, l.GetProperty("curators").GetInt64());
        Assert.Equal(6, l.GetProperty("decisionsByStaff").GetInt64());
    }

    // ---- interruttore ------------------------------------------------------------------------------

    [Fact]
    public async Task ConLInterruttoreSpentoIDatiPerPersonaRispondono404ELaPaginaGeneraleResta()
    {
        using var off = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Numbers:ReviewerStatsEnabled"] = "false" })));
        var admin = await SignIn("adm", admin: true, factory: off);
        var cur = await SignIn("cur", curator: true, factory: off);
        foreach (var url in new[] { "/v1/admin/reviewers", $"/v1/admin/reviewers/{cur.Id}" })
        {
            var r = await admin.Client.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("not_enabled", (await J(r)).GetProperty("error").GetString());
        }
        var me = await cur.Client.GetAsync("/v1/review/me/numbers");
        Assert.Equal(HttpStatusCode.NotFound, me.StatusCode);
        Assert.Equal("not_enabled", (await J(me)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.GetAsync("/v1/admin/metrics")).StatusCode);        // nessun nome: sempre acceso
        // Chi non ha i permessi vede i soliti errori, non un 404 che dica cosa c'è.
        Assert.Equal(HttpStatusCode.Forbidden, (await cur.Client.GetAsync("/v1/admin/reviewers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient(off).GetAsync("/v1/review/me/numbers")).StatusCode);
    }

    [Fact]
    public async Task IlRiepilogoDellaRevisioneDiceSeLaVoceINostriNumeriVaMostrata()
    {
        var cur = await SignIn("cur", curator: true);
        var plain = await SignIn("plain");
        Assert.True((await J(await cur.Client.GetAsync("/v1/review/summary"))).GetProperty("numbersEnabled").GetBoolean());       // interruttore acceso, curatore
        Assert.False((await J(await plain.Client.GetAsync("/v1/review/summary"))).GetProperty("numbersEnabled").GetBoolean());    // non curatore

        using var off = _factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Numbers:ReviewerStatsEnabled"] = "false" })));
        var curOff = await SignIn("curoff", curator: true, factory: off);
        Assert.False((await J(await curOff.Client.GetAsync("/v1/review/summary"))).GetProperty("numbersEnabled").GetBoolean());   // interruttore spento
    }

    // ---- giorni di Roma ------------------------------------------------------------------------------

    private static DateOnly LastSunday(int year, int month)
    {
        var d = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        return d.AddDays(-(int)d.DayOfWeek);
    }

    [Fact]
    public async Task IGiorniDiRomaTengonoContoDelCambioDOra()
    {
        var admin = await SignIn("adm", admin: true);
        var a = await Curator("ada");
        // Ottobre: l'ultima domenica dura 25 ore (00:00 a Roma = 22:00 UTC del giorno prima; 24:00 = 23:00 UTC).
        var oct = LastSunday(_y - 1, 10);
        var octDay = new DateTimeOffset(oct.Year, oct.Month, oct.Day, 0, 0, 0, TimeSpan.Zero);
        await Decided(a.Id, octDay.AddHours(-2), TimeSpan.FromHours(1), true);                 // 22:00 UTC del giorno prima = 00:00 a Roma: dentro
        await Decided(a.Id, octDay.AddHours(22).AddMinutes(59), TimeSpan.FromHours(1), true);  // 22:59 UTC = 23:59 a Roma: dentro
        await Decided(a.Id, octDay.AddHours(23), TimeSpan.FromHours(1), true);                 // 23:00 UTC = 00:00 del lunedì: fuori
        await Decided(a.Id, octDay.AddHours(-2).AddMinutes(-1), TimeSpan.FromHours(1), true);  // 21:59 UTC del giorno prima: fuori
        var o = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?from={oct:yyyy-MM-dd}&to={oct:yyyy-MM-dd}"));
        Assert.Equal(2, o.GetProperty("decisions").GetProperty("total").GetInt32());
        Assert.Equal(1, o.GetProperty("decisions").GetProperty("previousTotal").GetInt32());
        Assert.Equal(1, o.GetProperty("activeDays").GetInt32());

        // Marzo: l'ultima domenica dura 23 ore (00:00 a Roma = 23:00 UTC del giorno prima; 24:00 = 22:00 UTC).
        var mar = LastSunday(_y - 1, 3);
        var marDay = new DateTimeOffset(mar.Year, mar.Month, mar.Day, 0, 0, 0, TimeSpan.Zero);
        await Decided(a.Id, marDay.AddHours(-1), TimeSpan.FromHours(1), true);                 // dentro
        await Decided(a.Id, marDay.AddHours(21).AddMinutes(59), TimeSpan.FromHours(1), true);  // dentro
        await Decided(a.Id, marDay.AddHours(22), TimeSpan.FromHours(1), true);                 // lunedì: fuori
        await Decided(a.Id, marDay.AddHours(-1).AddMinutes(-1), TimeSpan.FromHours(1), true);  // sabato: fuori
        var m = await J(await admin.Client.GetAsync($"/v1/admin/reviewers/{a.Id}?from={mar:yyyy-MM-dd}&to={mar:yyyy-MM-dd}"));
        Assert.Equal(2, m.GetProperty("decisions").GetProperty("total").GetInt32());
        Assert.Equal(1, m.GetProperty("activeDays").GetInt32());
        Assert.Equal(1, m.GetProperty("byMonth").GetArrayLength());
    }
}
