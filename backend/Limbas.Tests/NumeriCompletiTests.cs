// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Api.Endpoints;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>
/// Le aggiunte per la scheda «Numeri» completa: persone al giorno del periodo prima, schede per tipo, Cultura per sezione, ricerche per giorno,
/// l'archivio (`/v1/admin/metrics/archive`), la coda ricostruita, gli iscritti e i curatori. Come negli altri test dei «Numeri», ogni test ha il suo anno
/// (orologio fisso al 15 giugno): il database è condiviso e i totali di sempre sono globali, quindi dove serve si confronta prima e dopo.
/// </summary>
[Collection("pg")]
public class NumeriCompletiTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";
    private static int _year = 2300;
    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly int _y = Interlocked.Increment(ref _year);
    private readonly FixedClock _clock;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly string _lang = "c" + Guid.NewGuid().ToString("N")[..10];
    private readonly Guid _project = Guid.NewGuid();
    private readonly List<Guid> _units = [];
    private readonly List<Guid> _users = [];
    private readonly List<string> _items = [];
    private readonly List<Guid> _authors = [];
    private Guid? _submitter;
    private DateTimeOffset Now => _clock.Now;
    private static readonly string[] Types = ["words", "forms", "voices", "sayings", "phrases", "course", "poems", "rhymes", "riddles", "curiosities", "authors", "readings"];

    public NumeriCompletiTests(PostgresFixture pg)
    {
        _pg = pg;
        _clock = new FixedClock(new DateTimeOffset(_y, 6, 15, 10, 0, 0, TimeSpan.Zero));
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000", ["Metrics:FlushSeconds"] = "3600", ["Public:CacheSeconds"] = "0" }));
            b.ConfigureServices(s => { s.AddSingleton<TimeProvider>(_clock); s.AddSingleton<Limbas.Application.IEmailSender>(_mail); });
        });
        using var db = pg.NewDb();
        db.Languages.Add(new Language { Code = _lang, Name = "Lingua " + _lang });
        db.Projects.Add(new Project { Id = _project, Slug = "p" + _lang, Name = "Prova" });
        db.SaveChanges();
    }

    public void Dispose()
    {
        _factory.Dispose();
        using var db = _pg.NewDb();
        var proposals = db.Proposals.Where(p => p.LanguageCode == _lang || _units.Contains(p.UnitId)).Select(p => p.Id);
        db.ProposalEvents.Where(e => proposals.Contains(e.ProposalId)).ExecuteDelete();
        db.Recordings.Where(r => proposals.Contains(r.ProposalId)).ExecuteDelete();
        db.Proposals.Where(p => p.LanguageCode == _lang || _units.Contains(p.UnitId)).ExecuteDelete();
        db.Units.Where(u => _units.Contains(u.Id)).ExecuteDelete();
        db.CultureReadings.Where(r => _items.Contains(r.ItemId!)).ExecuteDelete();
        db.CultureItems.Where(i => _items.Contains(i.Id)).ExecuteDelete();
        db.CultureAuthors.Where(a => _authors.Contains(a.Id)).ExecuteDelete();
        db.MetricDaily.Where(m => m.Day.Year == _y || m.Day.Year == _y - 1).ExecuteDelete();
        db.MetricDailyVisitors.Where(m => m.Day.Year == _y || m.Day.Year == _y - 1).ExecuteDelete();
        db.CuratorInvitations.Where(i => i.LanguageCode == _lang).ExecuteDelete();
        db.Curators.Where(c => c.LanguageCode == _lang || _users.Contains(c.UserId)).ExecuteDelete();
        db.Projects.Where(p => p.Id == _project).ExecuteDelete();
        db.Languages.Where(l => l.Code == _lang).ExecuteDelete();
        db.Sessions.Where(x => _users.Contains(x.UserId)).ExecuteDelete();
        db.LoginTokens.Where(x => _users.Contains(x.UserId)).ExecuteDelete();
        db.Users.Where(u => _users.Contains(u.Id)).ExecuteDelete();
    }

    // ---- aiuti ---------------------------------------------------------------------------

    private DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
    /// <summary>Gli ultimi 7 giorni, oggi compreso: il periodo prima è dal 23 all'8 giugno.</summary>
    private string Window => $"from={Today.AddDays(-6):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
    private static async Task<JsonElement> J(HttpResponseMessage r) { Assert.Equal(HttpStatusCode.OK, r.StatusCode); return await r.Content.ReadFromJsonAsync<JsonElement>(); }

    private async Task<HttpClient> SignIn(bool admin)
    {
        var email = $"nc.{Guid.NewGuid():N}@esempio.it";
        var c = _factory.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        await Accesso.EntraAsync(c, _mail, email);
        await using var db = _pg.NewDb();
        var id = await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync();
        _users.Add(id);
        if (admin) await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true));
        return c;
    }

    private async Task<Guid> User(DateTimeOffset created, bool suspended = false)
    {
        var id = Guid.NewGuid();
        _users.Add(id);
        await using var db = _pg.NewDb();
        db.Users.Add(new User { Id = id, Email = $"u.{id:N}@esempio.it", CreatedAt = created, EmailConfirmedAt = created, ConsentAt = created, IsSuspended = suspended });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> Unit(Guid? project = null, bool active = true, bool byPeople = false)
    {
        var id = Guid.NewGuid();
        _units.Add(id);
        await using var db = _pg.NewDb();
        db.Units.Add(new Unit { Id = id, ProjectId = project ?? PublicEndpoints.ArchiveId, Text = "u" + id.ToString("N"), Context = "", Active = active, AddedByPeople = byPeople });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task<Guid> Proposal(Guid unit, DateTimeOffset created, ProposalStatus status, DateTimeOffset? decided = null, ProposalOrigin origin = ProposalOrigin.User, string? lang = null, Guid? original = null)
    {
        var id = Guid.NewGuid();
        await using var db = _pg.NewDb();
        db.Proposals.Add(new Proposal { Id = id, UnitId = unit, LanguageCode = lang ?? _lang, Text = "t" + id.ToString("N")[..10], Origin = origin, Status = status, CreatedAt = created, DecidedAt = decided, OriginalProposalId = original });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task Event(Guid proposal, ProposalStatus? from, ProposalStatus to, DateTimeOffset at)
    {
        await using var db = _pg.NewDb();
        db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = proposal, FromStatus = from, ToStatus = to, At = at });
        await db.SaveChangesAsync();
    }

    private async Task<string> Item(string kind, string status, DateTimeOffset? decided = null, bool contributed = true, Guid? author = null)
    {
        var id = "nc-" + Guid.NewGuid().ToString("N");
        _items.Add(id);
        await using var db = _pg.NewDb();
        db.CultureItems.Add(new CultureItem
        {
            Id = id, Kind = kind, LanguageCode = _lang, Title = "Pezzo " + id, AuthorId = author, Status = status, Active = status == CultureStatus.Approved,
            SourceFile = contributed ? "contributo" : "file.json", License = contributed ? "CC BY-SA 4.0" : "pubblico dominio",
            RightsConsentAt = contributed ? Now : null, RightsConsentVersion = contributed ? "1" : null,
            SubmittedBy = contributed ? _submitter ??= await User(Now.AddDays(-400)) : null, SubmittedAt = contributed ? decided?.AddDays(-1) ?? Now : null, DecidedAt = decided,
        });
        await db.SaveChangesAsync();
        return id;
    }

    // ---- chi può ------------------------------------------------------------------------

    [Fact]
    public async Task LeRottePerChiAmministraRestanoSoloPerChiAmministra()
    {
        var anon = _factory.CreateClient();
        var plain = await SignIn(admin: false);
        foreach (var url in new[] { "/v1/admin/metrics/archive", "/v1/admin/metrics", "/v1/admin/metrics/visits", "/v1/admin/metrics/searches", "/v1/admin/metrics/consultation" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync(url)).StatusCode);
        }
        var admin = await SignIn(admin: true);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/v1/admin/metrics/archive?from=ieri")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/v1/admin/metrics/archive")).StatusCode);
    }

    // ---- visite, ricerche, consultazione -------------------------------------------------

    private async Task Metric(DateOnly day, string metric, string dim1 = "", string dim2 = "", int count = 1)
    {
        await using var db = _pg.NewDb();
        db.MetricDaily.Add(new MetricDaily { Day = day, Metric = metric, Dim1 = dim1, Dim2 = dim2, Count = count });
        await db.SaveChangesAsync();
    }

    private async Task Visitors(DateOnly day, int visitors)
    {
        await using var db = _pg.NewDb();
        db.MetricDailyVisitors.Add(new MetricDailyVisitors { Day = day, Scope = "sito", Visitors = visitors });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task LePersoneAlGiornoHannoIlConfrontoConIlPeriodoPrimaESoloSuiGiorniContati()
    {
        // Il periodo è 7 giorni (9–15 giugno), quello prima 2–8 giugno. Prima si contava solo da 6 giugno: tre giorni da 100, 200, 300.
        var admin = await SignIn(admin: true);
        for (var i = 0; i < 7; i++) await Visitors(Today.AddDays(-i), 400);
        await Visitors(new DateOnly(_y, 6, 6), 100);
        await Visitors(new DateOnly(_y, 6, 7), 200);
        await Visitors(new DateOnly(_y, 6, 8), 300);
        await Metric(new DateOnly(_y, 6, 6), "visita", "home");
        var visits = await J(await admin.GetAsync("/v1/admin/metrics/visits?" + Window));
        var perDay = visits.GetProperty("visitorsPerDay");
        Assert.Equal(400, perDay.GetProperty("average").GetInt64());
        // Contando dall'inizio dei giorni di questo test e dagli eventuali giorni di altri anni: il confronto vale solo sui giorni del periodo prima
        // in cui si contava, quindi i giorni 2–5 giugno non fanno scendere la media. 100+200 su due giorni (6 e 7; l'8 salta con oggi) = 150, e solo se `countingSince` cade il 6.
        var since = visits.GetProperty("countingSince").GetString()!;
        var previous = perDay.GetProperty("previousAverage").GetInt64();
        if (string.CompareOrdinal(since, $"{_y}-06-06") >= 0) Assert.Equal(150, previous); // 6 e 7 giugno: l'8 è l'ultimo giorno del periodo prima e salta con oggi
        else Assert.True(previous is > 0 and <= 150);

        // Un periodo senza giorni prima contati non ha il confronto.
        var old = await J(await admin.GetAsync($"/v1/admin/metrics/visits?from={_y - 1}-06-09&to={_y - 1}-06-15"));
        Assert.Equal(0, old.GetProperty("visitorsPerDay").GetProperty("previousAverage").GetInt64());
    }

    [Fact]
    public async Task LeSchedeApertePerTipoDividonoLaCulturaEcontanoPaesiEAscolti()
    {
        var admin = await SignIn(admin: true);
        var d = Today.AddDays(-1);
        await Metric(d, "scheda_parola", "casa", "", 5);
        await Metric(d, "scheda_modo", Guid.NewGuid().ToString(), "", 3);
        await Metric(d, "scheda_frase", Guid.NewGuid().ToString(), "", 2);
        await Metric(d, "pezzo_cultura", "x1", CultureKinds.Poem, 7);
        await Metric(d, "pezzo_cultura", "x2", CultureKinds.Lullaby, 4);
        await Metric(d, "pezzo_cultura", "x3", CultureKinds.Song, 1);
        await Metric(d, "pezzo_cultura", "x4", CultureKinds.Riddles, 6);
        await Metric(d, "pezzo_cultura", "x5", CultureKinds.Curiosity, 9);
        await Metric(d, "autore_cultura", Guid.NewGuid().ToString(), "", 8);
        await Metric(d, "filtro_comune", "Sassari", "atlante", 11);
        await Metric(d, "ascolto", "sdc", "Sassari", 12);
        var visits = await J(await admin.GetAsync("/v1/admin/metrics/visits?" + Window));
        var types = visits.GetProperty("cardsByType").EnumerateArray().ToDictionary(t => t.GetProperty("type").GetString()!, t => t.GetProperty("count").GetInt64());
        Assert.Equal(["parole", "modi", "frasi", "poesie", "filastrocche", "indovinelli", "curiosita", "autori", "paesi", "ascolti"], types.Keys.ToArray());
        Assert.Equal((5, 3, 2, 7, 5, 6, 9, 8, 11, 12), (types["parole"], types["modi"], types["frasi"], types["poesie"], types["filastrocche"], types["indovinelli"], types["curiosita"], types["autori"], types["paesi"], types["ascolti"]));
        // «schede aperte» (il totale della Panoramica) non cambia: sono le stesse cinque misure di prima.
        Assert.Equal(5 + 3 + 2 + 7 + 4 + 1 + 6 + 9 + 8, visits.GetProperty("cardsOpened").GetProperty("value").GetInt64());
    }

    [Fact]
    public async Task LaCulturaPiuApertaPerSezioneHaLePrimeCinqueEMaiPezziNonPubblicati()
    {
        var admin = await SignIn(admin: true);
        var d = Today.AddDays(-1);
        var counts = new[] { 10, 9, 8, 7, 6, 5, 4 };
        var rhymes = new List<string>();
        foreach (var n in counts) { var id = await Item(CultureKinds.Rhyme, CultureStatus.Approved); rhymes.Add(id); await Metric(d, "pezzo_cultura", id, CultureKinds.Rhyme, n); }
        var hidden = await Item(CultureKinds.Song, CultureStatus.Pending);
        await Metric(d, "pezzo_cultura", hidden, CultureKinds.Song, 99);
        var riddle = await Item(CultureKinds.Riddles, CultureStatus.Approved, contributed: false);
        await Metric(d, "pezzo_cultura", riddle, CultureKinds.Riddles, 3);
        var consultation = await J(await admin.GetAsync("/v1/admin/metrics/consultation?" + Window));
        var sections = consultation.GetProperty("cultureBySection").EnumerateArray().ToDictionary(s => s.GetProperty("section").GetString()!, s => s.GetProperty("items"));
        Assert.Equal(["filastrocche", "indovinelli", "poesie", "curiosita"], sections.Keys.ToArray());
        var top = sections["filastrocche"].EnumerateArray().Select(i => (i.GetProperty("id").GetString()!, i.GetProperty("count").GetInt64())).ToArray();
        Assert.Equal(rhymes.Take(5).Zip(counts, (id, n) => (id, (long)n)).ToArray(), top);
        Assert.DoesNotContain(hidden, top.Select(t => t.Item1));
        Assert.Equal(riddle, Assert.Single(sections["indovinelli"].EnumerateArray()).GetProperty("id").GetString());
        Assert.Empty(sections["poesie"].EnumerateArray());
    }

    [Fact]
    public async Task LeRicerchePerGiornoCoprononoOgniGiornoELaSogliaDeiTreResta()
    {
        var admin = await SignIn(admin: true);
        var d = Today.AddDays(-2);
        await Metric(d, "ricerca", "home", "trovato", 8);
        await Metric(d, "ricerca", "home", "vuota", 2);
        await Metric(Today, "ricerca", "archivio", "vuota", 1);
        await using (var db = _pg.NewDb())
        {
            // Due soli visitatori: il testo non si mostra, ma i totali del giorno sì.
            db.SearchDaily.Add(new SearchDaily { Day = d, Term = "ciabattaprova", Found = false, Matched = "", Count = 2, HomeCount = 2, Visitors = 2 });
            await db.SaveChangesAsync();
        }
        var searches = await J(await admin.GetAsync("/v1/admin/metrics/searches?" + Window));
        var daily = searches.GetProperty("daily").EnumerateArray().ToList();
        Assert.Equal(7, daily.Count);
        Assert.Equal($"{Today.AddDays(-6):yyyy-MM-dd}", daily[0].GetProperty("day").GetString());
        var two = daily.Single(x => x.GetProperty("day").GetString() == $"{d:yyyy-MM-dd}");
        Assert.Equal((10, 2), (two.GetProperty("searches").GetInt64(), two.GetProperty("notFound").GetInt64()));
        Assert.Equal((1, 1), (daily[^1].GetProperty("searches").GetInt64(), daily[^1].GetProperty("notFound").GetInt64()));
        Assert.Equal(0, daily[0].GetProperty("searches").GetInt64());
        Assert.DoesNotContain("ciabattaprova", searches.GetRawText());
        Assert.Equal(3, searches.GetProperty("minVisitors").GetInt32());
    }

    [Fact]
    public async Task LeRottePrincipaliDelSitoCompaionoSempreAncheSenzaErrori()
    {
        var admin = await SignIn(admin: true);
        await Metric(Today, "api", "/v1/search", "2xx/lt100ms", 40);
        await Metric(Today, "api", "/v1/search", "5xx/ge1s", 1);
        var technical = await J(await admin.GetAsync("/v1/admin/metrics/technical?" + Window));
        var main = technical.GetProperty("main").EnumerateArray().ToList();
        Assert.Equal(["/v1/search", "/v1/word", "/v1/voices/{id:guid}/audio"], main.Select(m => m.GetProperty("route").GetString()!).ToArray());
        Assert.Equal((41, 1, 1), (main[0].GetProperty("requests").GetInt64(), main[0].GetProperty("errors5xx").GetInt64(), main[0].GetProperty("slow").GetInt64()));
        Assert.Equal(0, main[1].GetProperty("requests").GetInt64());
    }

    // ---- l'archivio -----------------------------------------------------------------------

    [Fact]
    public async Task LArchivioContaSoloLeCoseApprovateNelPeriodoMandateDaPersoneEDividePerGiornoELingua()
    {
        var admin = await SignIn(admin: true);
        var before = await J(await admin.GetAsync("/v1/admin/metrics/archive?" + Window));

        // Forme: due di persone e una importata, tutte approvate nel periodo; una rifiutata e una fuori periodo non contano come nuove.
        // 22:30 UTC del giorno prima, in giugno, è già il giorno dopo a Roma: la barra sta nel giorno giusto.
        var day = new DateTimeOffset(_y, 6, 14, 22, 30, 0, TimeSpan.Zero);
        var word = await Unit();
        await Proposal(word, day.AddDays(-3), ProposalStatus.Approved, day);
        await Proposal(await Unit(), day.AddDays(-3), ProposalStatus.Approved, day.AddDays(-2).AddHours(12));
        await Proposal(await Unit(), day.AddDays(-3), ProposalStatus.Approved, day, ProposalOrigin.Import);
        await Proposal(word, day.AddDays(-3), ProposalStatus.Rejected, day);
        await Proposal(await Unit(), day.AddDays(-30), ProposalStatus.Approved, day.AddDays(-20));
        await Proposal(word, day, ProposalStatus.Pending);
        // Una parola aggiunta da una persona: nuova nel giorno della prima forma approvata; l'altra aspetta e conta come «in attesa», non come nuova.
        var added = await Unit(byPeople: true);
        await Proposal(added, day.AddDays(-2), ProposalStatus.Approved, day.AddDays(-1));
        var waiting = await Unit(active: false, byPeople: true);
        await Proposal(waiting, day, ProposalStatus.Pending);
        // Frasi e proverbi.
        await Proposal(await Unit(PhraseProjects.SayingsId), day.AddDays(-2), ProposalStatus.Approved, day.AddDays(-1));
        await Proposal(await Unit(PhraseProjects.DailyId), day.AddDays(-2), ProposalStatus.Pending);
        await Proposal(await Unit(CourseProject.Id), day.AddDays(-2), ProposalStatus.Approved, day.AddDays(-1));
        // Voci.
        await using (var db = _pg.NewDb())
        {
            var p = await Proposal(await Unit(), day.AddDays(-40), ProposalStatus.Approved, day.AddDays(-30));
            db.Recordings.Add(new Recording { Id = Guid.NewGuid(), ProposalId = p, SubmittedProposalId = p, Status = RecordingStatus.Approved, ConsentAt = day, CreatedAt = day, DecidedAt = day });
            db.Recordings.Add(new Recording { Id = Guid.NewGuid(), ProposalId = p, SubmittedProposalId = p, Status = RecordingStatus.Pending, ConsentAt = day, CreatedAt = day });
            await db.SaveChangesAsync();
        }
        // Cultura: una poesia con il suo autore nuovo, una filastrocca di un contributo, una caricata dal file (non è nuova), una in attesa; una lettura.
        var author = Guid.NewGuid();
        _authors.Add(author);
        await using (var db = _pg.NewDb())
        {
            db.CultureAuthors.Add(new CultureAuthor { Id = author, Name = "Autore " + author, Place = "Sassari", BornYear = 1900, NameKey = "a" + author.ToString("N"), PlaceKey = "sassari", CreatedAt = day.AddDays(-1), UpdatedAt = day });
            await db.SaveChangesAsync();
        }
        var poem = await Item(CultureKinds.Poem, CultureStatus.Approved, day, author: author);
        await Item(CultureKinds.Rhyme, CultureStatus.Approved, day);
        await Item(CultureKinds.Song, CultureStatus.Approved, day.AddDays(-1));
        await Item(CultureKinds.Rhyme, CultureStatus.Approved, day, contributed: false);
        await Item(CultureKinds.Curiosity, CultureStatus.Pending);
        await using (var db = _pg.NewDb())
        {
            db.CultureReadings.Add(new CultureReading { Id = Guid.NewGuid(), ItemId = poem, Status = RecordingStatus.Approved, ConsentAt = day, CreatedAt = day, DecidedAt = day });
            await db.SaveChangesAsync();
        }
        // Una lingua senza niente nel periodo compare lo stesso, con zero.
        var r = await J(await admin.GetAsync("/v1/admin/metrics/archive?" + Window));

        Assert.Equal(["words", "forms", "voices", "sayings", "phrases", "course", "poems", "rhymes", "riddles", "curiosities", "authors", "readings"],
            r.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("type").GetString()!).ToArray());
        var rows = r.GetProperty("rows").EnumerateArray().ToDictionary(x => x.GetProperty("type").GetString()!);
        var rowsBefore = before.GetProperty("rows").EnumerateArray().ToDictionary(x => x.GetProperty("type").GetString()!);
        long New(string t) => rows[t].GetProperty("new").GetInt64();
        long Delta(string t, string field) => rows[t].GetProperty(field).GetInt64() - rowsBefore[t].GetProperty(field).GetInt64();
        // Le nuove sono esatte (il periodo è di questo test): le forme sono le due di persone nel periodo e quella della parola aggiunta; l'importata,
        // la rifiutata e quella di venti giorni prima no. Una filastrocca caricata dal file non è nuova.
        Assert.Equal((3, 1, 1, 1, 0, 1, 1, 2, 0, 0, 1, 1), (New("forms"), New("words"), New("voices"), New("sayings"), New("phrases"), New("course"), New("poems"), New("rhymes"), New("riddles"), New("curiosities"), New("authors"), New("readings")));
        Assert.Equal(12, r.GetProperty("newTotal").GetInt64());
        Assert.Equal(Types.Sum(New), r.GetProperty("newTotal").GetInt64());
        // In attesa: la forma sulla parola che c'è, la parola aggiunta che aspetta (conta come parola, non come forma), la frase, la voce, la curiosità. Gli autori non hanno coda.
        Assert.Equal((1L, 1L, 1L, 1L, 1L, 0L), (Delta("forms", "pending"), Delta("words", "pending"), Delta("voices", "pending"), Delta("phrases", "pending"), Delta("curiosities", "pending"), Delta("readings", "pending")));
        Assert.Equal(JsonValueKind.Null, rows["authors"].GetProperty("pending").ValueKind);
        // Le forme in tutto: quattro approvate sulla parola, la forma della parola aggiunta e quella della voce; le importate si separano.
        Assert.Equal(6, Delta("forms", "total"));
        Assert.Equal(1, Delta("forms", "imported"));
        Assert.Equal(JsonValueKind.Null, rows["words"].GetProperty("imported").ValueKind);
        Assert.Equal((6L, 1L, 1L, 1L, 1L, 1L), (Delta("words", "total"), Delta("voices", "total"), Delta("sayings", "total"), Delta("poems", "total"), Delta("authors", "total"), Delta("readings", "total")));

        // Per giorno: il 14 alle 22:30 UTC è il 15 a Roma, il 13 alle 22:30 UTC è il 14.
        var daily = r.GetProperty("daily").EnumerateArray().ToDictionary(x => x.GetProperty("day").GetString()!);
        Assert.Equal(7, daily.Count);
        long Group(string d, string g) => daily[$"{_y}-06-{d}"].GetProperty(g).GetInt64();
        Assert.Equal((1L, 2L, 1L), (Group("13", "forms"), Group("14", "forms"), Group("15", "forms")));
        Assert.Equal((2L, 0L), (Group("14", "phrases"), Group("15", "phrases")));
        // L'autore conta nel giorno del suo primo pezzo approvato (15), non in quello in cui è stato creato (14).
        Assert.Equal((1L, 5L), (Group("14", "culture"), Group("15", "culture")));
        Assert.Equal(12, daily.Values.Sum(x => x.GetProperty("forms").GetInt64() + x.GetProperty("phrases").GetInt64() + x.GetProperty("culture").GetInt64()));

        // Per lingua: solo le approvate nel periodo, una riga per lingua, senza nomi di persona.
        var byLanguage = r.GetProperty("formsByLanguage").EnumerateArray().Single(x => x.GetProperty("code").GetString() == _lang);
        Assert.Equal(3, byLanguage.GetProperty("approved").GetInt64());
        Assert.Equal("Lingua " + _lang, byLanguage.GetProperty("name").GetString());
        Assert.DoesNotContain("@", r.GetRawText());
    }

    // ---- la coda, gli iscritti e i curatori ----------------------------------------------------

    [Fact]
    public async Task LaCodaDiOgniGiornoSiRicostruisceDaInvioEDecisione()
    {
        var admin = await SignIn(admin: true);
        var unit = await Unit();
        var start = new DateTimeOffset(_y, 6, 9, 0, 0, 0, TimeSpan.FromHours(2)).ToUniversalTime(); // 9 giugno a Roma
        await Proposal(unit, start.AddDays(-5), ProposalStatus.Pending);                                    // già in coda prima del periodo, ancora lì
        await Proposal(unit, start.AddDays(-5), ProposalStatus.Approved, start.AddDays(2).AddHours(10));    // in coda fino all'11, poi decisa
        await Proposal(unit, start.AddDays(1).AddHours(9), ProposalStatus.Rejected, start.AddDays(4).AddHours(9)); // arriva il 10, decisa il 13
        await Proposal(unit, start.AddDays(3).AddHours(9), ProposalStatus.Pending);                         // arriva il 12
        await Proposal(unit, start.AddDays(3).AddHours(9), ProposalStatus.Withdrawn);                       // ritirata: non è mai stata in coda
        var metrics = await J(await admin.GetAsync("/v1/admin/metrics?" + Window));
        var history = metrics.GetProperty("queueHistory").EnumerateArray().ToList();
        Assert.Equal(7, history.Count);
        var days = history.Select(h => h.GetProperty("day").GetString()!).ToArray();
        Assert.Equal([$"{_y}-06-09", $"{_y}-06-10", $"{_y}-06-11", $"{_y}-06-12", $"{_y}-06-13", $"{_y}-06-14", $"{_y}-06-15"], days);
        var pending = history.Select(h => h.GetProperty("pending").GetInt64()).ToArray();
        // Rispetto al giorno prima del periodo (le due già in coda): +1 il 10, -1 l'11, +1 il 12, -1 il 13, poi ferma. L'ultimo giorno è la coda di adesso.
        var baseline = pending[0];
        Assert.Equal([baseline, baseline + 1, baseline, baseline + 1, baseline, baseline, baseline], pending);
        Assert.Equal(metrics.GetProperty("queue").GetProperty("pending").GetInt64(), pending[^1]);
        Assert.True(baseline >= 2);
    }

    [Fact]
    public async Task LaCodaContaChiEraInAttesaAncheSeOraELaPortataViaEIgnoraLeCorrezioniNateGiaDecise()
    {
        var admin = await SignIn(admin: true);
        var unit = await Unit();
        var start = new DateTimeOffset(_y, 6, 9, 0, 0, 0, TimeSpan.FromHours(2)).ToUniversalTime();
        async Task<long[]> Pending() => (await J(await admin.GetAsync("/v1/admin/metrics?" + Window))).GetProperty("queueHistory").EnumerateArray().Select(h => h.GetProperty("pending").GetInt64()).ToArray();
        var before = await Pending();

        // Ritirata, sostituita e tolta: erano in coda, l'uscita è il primo evento da «in attesa» (senza DecidedAt).
        var withdrawn = await Proposal(unit, start.AddDays(1).AddHours(9), ProposalStatus.Withdrawn);   // arriva il 10, esce il 12
        await Event(withdrawn, ProposalStatus.Pending, ProposalStatus.Withdrawn, start.AddDays(3).AddHours(9));
        var superseded = await Proposal(unit, start.AddDays(1).AddHours(9), ProposalStatus.Superseded); // arriva il 10, esce l'11
        await Event(superseded, ProposalStatus.Pending, ProposalStatus.Superseded, start.AddDays(2).AddHours(9));
        var removed = await Proposal(unit, start.AddDays(2).AddHours(9), ProposalStatus.Removed);       // arriva l'11, esce il 14
        await Event(removed, ProposalStatus.Pending, ProposalStatus.Removed, start.AddDays(5).AddHours(9));
        // Una correzione di una forma già approvata nasce già decisa (DecidedAt ereditato, prima della nascita): non è mai stata in coda.
        var old = await Proposal(unit, start.AddDays(-20), ProposalStatus.Superseded, start.AddDays(-10));
        await Proposal(unit, start.AddDays(2).AddHours(9), ProposalStatus.Approved, start.AddDays(-10), original: old);

        var after = await Pending();
        var delta = after.Zip(before, (a, b) => a - b).ToArray();
        // Giorni 9..15: +2 il 10, -1 l'11 (+1 l'arrivo della terza), -1 il 12, poi la terza esce il 14.
        Assert.Equal([0L, 2L, 2L, 1L, 1L, 0L, 0L], delta);
    }

    [Fact]
    public async Task IlTempoDiUnaLinguaConUnCuratoreSoloNonEsceSeLeStatisticheDiPersonaSonoSpente()
    {
        var admin = await SignIn(admin: true);
        var curator = await User(Now.AddDays(-300));
        await using (var db = _pg.NewDb()) { db.Curators.Add(new Curator { UserId = curator, LanguageCode = _lang, CreatedAt = Now.AddDays(-100) }); await db.SaveChangesAsync(); }
        var unit = await Unit();
        await Proposal(unit, Now.AddDays(-3), ProposalStatus.Approved, Now.AddDays(-2));
        var row = (await J(await admin.GetAsync("/v1/admin/metrics?" + Window))).GetProperty("languages").EnumerateArray().Single(x => x.GetProperty("code").GetString() == _lang);
        Assert.Equal(1, row.GetProperty("curators").GetInt32());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("medianSeconds").ValueKind);
        Assert.Equal(JsonValueKind.Null, row.GetProperty("p90Seconds").ValueKind);
    }

    [Fact]
    public async Task UnCuratoreConUnaRigaSenzaDataNonEDiventatoCuratoreNelPeriodo()
    {
        var admin = await SignIn(admin: true);
        var before = await J(await admin.GetAsync("/v1/admin/metrics?" + Window));
        var other = "c" + Guid.NewGuid().ToString("N")[..10];
        await using (var db = _pg.NewDb()) { db.Languages.Add(new Language { Code = other, Name = "Altra " + other }); await db.SaveChangesAsync(); }
        try
        {
            var person = await User(Now.AddDays(-300));
            await using (var db = _pg.NewDb())
            {
                db.Curators.AddRange(new Curator { UserId = person, LanguageCode = _lang, CreatedAt = Now.AddDays(-2) }, new Curator { UserId = person, LanguageCode = other, CreatedAt = null });
                await db.SaveChangesAsync();
            }
            var after = await J(await admin.GetAsync("/v1/admin/metrics?" + Window));
            long Num(JsonElement r, string b) => r.GetProperty("curators").GetProperty(b).GetInt64();
            Assert.Equal(1, Num(after, "total") - Num(before, "total"));
            Assert.Equal(0, Num(after, "new") - Num(before, "new"));
        }
        finally
        {
            await using var db = _pg.NewDb();
            await db.Curators.Where(c => c.LanguageCode == other).ExecuteDeleteAsync();
            await db.Languages.Where(l => l.Code == other).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task LArchivioNonContaCorrezioniDiCaricamentiParoleRinateEAutoriDiVecchiPezzi()
    {
        var admin = await SignIn(admin: true);
        var before = await J(await admin.GetAsync("/v1/admin/metrics/archive?" + Window));
        var day = new DateTimeOffset(_y, 6, 12, 10, 0, 0, TimeSpan.Zero);
        var outside = day.AddDays(-30);
        // Una forma caricata da un file e poi corretta da una persona: la correzione non è «nuova da una persona».
        var unit = await Unit();
        var root = await Proposal(unit, outside, ProposalStatus.Superseded, outside, ProposalOrigin.Import);
        await Proposal(unit, day, ProposalStatus.Approved, outside, original: root);
        // Una parola già approvata prima del periodo, poi sostituita da una correzione approvata dentro: non rinasce.
        var added = await Unit(byPeople: true);
        var first = await Proposal(added, outside, ProposalStatus.Superseded, outside);
        await Event(first, ProposalStatus.Pending, ProposalStatus.Approved, outside);
        await Proposal(added, day, ProposalStatus.Approved, day, original: first);
        // Un autore creato nel periodo ma il cui primo pezzo approvato è di prima: non è un autore nuovo.
        var author = Guid.NewGuid();
        _authors.Add(author);
        await using (var db = _pg.NewDb())
        {
            db.CultureAuthors.Add(new CultureAuthor { Id = author, Name = "Autore " + author, Place = "Sassari", BornYear = 1900, NameKey = "a" + author.ToString("N"), PlaceKey = "sassari", CreatedAt = day, UpdatedAt = day });
            await db.SaveChangesAsync();
        }
        await Item(CultureKinds.Poem, CultureStatus.Approved, outside, author: author);

        var after = await J(await admin.GetAsync("/v1/admin/metrics/archive?" + Window));
        long New(JsonElement r, string t) => r.GetProperty("rows").EnumerateArray().Single(x => x.GetProperty("type").GetString() == t).GetProperty("new").GetInt64();
        Assert.Equal(0, New(after, "forms") - New(before, "forms") - 1); // solo la correzione della parola aggiunta (di una persona) è una forma nuova
        Assert.Equal(0, New(after, "words") - New(before, "words"));
        Assert.Equal(0, New(after, "authors") - New(before, "authors"));
    }

    [Fact]
    public async Task LaMediaDelleVisiteNonContaOggiENeiDuePeriodiLeFinestreSonoDiGiorniInteri()
    {
        var admin = await SignIn(admin: true);
        await Metric(Today.AddDays(-13), "visita", "home");
        for (var i = 1; i <= 6; i++) await Visitors(Today.AddDays(-i), 400);
        await Visitors(Today, 50);                       // mezza giornata: non entra
        for (var i = 8; i <= 13; i++) await Visitors(Today.AddDays(-i), 100);
        await Visitors(Today.AddDays(-7), 9000);         // l'ultimo giorno del periodo prima: salta con oggi
        var perDay = (await J(await admin.GetAsync("/v1/admin/metrics/visits?" + Window))).GetProperty("visitorsPerDay");
        Assert.Equal(400, perDay.GetProperty("average").GetInt64());
        Assert.Equal(100, perDay.GetProperty("previousAverage").GetInt64());
    }

    [Fact]
    public async Task GliIscrittiEICuratoriSiContanoUnaVoltaSolaESenzaNomi()
    {
        var admin = await SignIn(admin: true);
        var before = await J(await admin.GetAsync("/v1/admin/metrics?" + Window));
        var other = "c" + Guid.NewGuid().ToString("N")[..10];
        await using (var db = _pg.NewDb()) { db.Languages.Add(new Language { Code = other, Name = "Altra " + other }); await db.SaveChangesAsync(); }
        try
        {
            // Una persona cura due lingue e conta una volta; un'altra è nuova nel periodo; una sospesa non conta; un invito aperto e uno scaduto.
            var both = await User(Now.AddDays(-300));
            var fresh = await User(Now.AddDays(-30));
            var suspended = await User(Now.AddDays(-300), suspended: true);
            await using (var db = _pg.NewDb())
            {
                db.Curators.AddRange(new Curator { UserId = both, LanguageCode = _lang, CreatedAt = Now.AddDays(-200) }, new Curator { UserId = both, LanguageCode = other, CreatedAt = Now.AddDays(-100) },
                    new Curator { UserId = fresh, LanguageCode = _lang, CreatedAt = Now.AddDays(-2) }, new Curator { UserId = suspended, LanguageCode = _lang, CreatedAt = Now.AddDays(-2) });
                db.CuratorInvitations.AddRange(
                    new CuratorInvitation { Id = Guid.NewGuid(), Email = "a@esempio.it", LanguageCode = _lang, InvitedById = both, CreatedAt = Now.AddDays(-1), ExpiresAt = Now.AddDays(6) },
                    new CuratorInvitation { Id = Guid.NewGuid(), Email = "b@esempio.it", LanguageCode = _lang, InvitedById = both, CreatedAt = Now.AddDays(-20), ExpiresAt = Now.AddDays(-13) },
                    new CuratorInvitation { Id = Guid.NewGuid(), Email = "c@esempio.it", LanguageCode = _lang, InvitedById = both, CreatedAt = Now.AddDays(-1), ExpiresAt = Now.AddDays(6), WithdrawnAt = Now });
                await db.SaveChangesAsync();
            }
            var unit = await Unit();
            await Proposal(unit, Now.AddDays(-1), ProposalStatus.Pending, lang: other);
            await Proposal(unit, Now.AddDays(-1), ProposalStatus.Pending, lang: other);

            var after = await J(await admin.GetAsync("/v1/admin/metrics?" + Window));
            long Num(JsonElement r, string a, string b) => r.GetProperty(a).GetProperty(b).GetInt64();
            // Tre iscritti in più, due curatori in più (la sospesa non conta, chi cura due lingue conta una volta).
            Assert.Equal(3, Num(after, "users", "total") - Num(before, "users", "total"));
            Assert.Equal(2, Num(after, "curators", "total") - Num(before, "curators", "total"));
            Assert.Equal(1, Num(after, "curators", "new") - Num(before, "curators", "new"));
            Assert.Equal(1, Num(after, "curators", "openInvitations") - Num(before, "curators", "openInvitations"));
            Assert.Equal(2, Num(after, "curators", "languagesCovered") - Num(before, "curators", "languagesCovered"));
            Assert.Equal(1, Num(after, "curators", "languagesTotal") - Num(before, "curators", "languagesTotal"));
            Assert.DoesNotContain(after.GetProperty("curators").GetProperty("withoutCurator").EnumerateArray(), x => x.GetProperty("code").GetString() == other);

            // Senza curatore: la lingua compare con le proposte che aspettano.
            await using (var db = _pg.NewDb()) await db.Curators.Where(c => c.LanguageCode == other).ExecuteDeleteAsync();
            var without = (await J(await admin.GetAsync("/v1/admin/metrics?" + Window))).GetProperty("curators").GetProperty("withoutCurator").EnumerateArray()
                .Single(x => x.GetProperty("code").GetString() == other);
            Assert.Equal(2, without.GetProperty("pending").GetInt64());
            // Niente per persona: nessun id, email o nome nella parte nuova della risposta.
            var curators = after.GetProperty("curators").GetRawText();
            Assert.DoesNotContain("@", curators);
            Assert.DoesNotContain("userId", curators, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(["total", "active", "new", "openInvitations", "languagesCovered", "languagesTotal", "withoutCurator"],
                after.GetProperty("curators").EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(["total"], after.GetProperty("users").EnumerateObject().Select(p => p.Name).ToArray());
        }
        finally
        {
            await using var db = _pg.NewDb();
            await db.Proposals.Where(p => p.LanguageCode == other).ExecuteDeleteAsync();
            await db.Curators.Where(c => c.LanguageCode == other).ExecuteDeleteAsync();
            await db.Languages.Where(l => l.Code == other).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task IlCsvPortaLePersoneLeCoseNuoveELaCodaSenzaTesti()
    {
        var admin = await SignIn(admin: true);
        await Visitors(Today, 77);
        var response = await admin.GetAsync("/v1/admin/metrics.csv?" + Window);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var csv = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("giorno,misura,dettaglio1,dettaglio2,conteggio\r\n", csv);
        Assert.Contains($"{Today:yyyy-MM-dd},persone,,,77\r\n", csv);
        Assert.Contains($"{Today:yyyy-MM-dd},archivio_nuovi,cultura_e_voci,,", csv);
        Assert.Contains($"{Today:yyyy-MM-dd},coda_in_attesa,,,", csv);
    }
}
