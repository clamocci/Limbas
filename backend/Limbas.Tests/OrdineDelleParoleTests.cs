// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Limbas.Tests;

/// <summary>L'ordine delle parole proposte da `next` e la prenotazione per cinque minuti.</summary>
[Collection("pg")]
public class OrdineDelleParoleTests : IDisposable
{
    private const string Origin = "http://limbas.localhost";

    /// <summary>Un orologio che si porta avanti a mano.</summary>
    private sealed class Clock : TimeProvider
    {
        public TimeSpan Offset;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }

    private readonly PostgresFixture _pg;
    private readonly CapturingEmailSender _mail = new();
    private readonly Clock _clock = new();
    private readonly WebApplicationFactory<Program> _app;
    private readonly Guid _variants = Guid.NewGuid(), _plain = Guid.NewGuid();
    private readonly string _vSlug = "v" + Guid.NewGuid().ToString("N")[..10], _pSlug = "m" + Guid.NewGuid().ToString("N")[..10];

    public OrdineDelleParoleTests(PostgresFixture pg)
    {
        _pg = pg;
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
                { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Web:BaseUrl"] = Origin, ["RateLimits:AuthPerHour"] = "1000" }));
            b.ConfigureServices(s => { s.AddSingleton<IEmailSender>(_mail); s.AddSingleton<TimeProvider>(_clock); });
        });
        using var db = pg.NewDb();
        db.Projects.Add(new Project { Id = _variants, Slug = _vSlug, Name = "Parole", UploadTokenHash = "x", AllowsVariants = true, AllLanguages = true });
        db.Projects.Add(new Project { Id = _plain, Slug = _pSlug, Name = "Frasi", UploadTokenHash = "y", AllowsVariants = false, AllLanguages = true });
        db.SaveChanges();
    }

    public void Dispose() => _app.Dispose();

    private async Task<(HttpClient Client, Guid Id)> SignIn(string tag)
    {
        var email = $"{tag}.{Guid.NewGuid():N}@esempio.it";
        var c = _app.CreateClient();
        c.DefaultRequestHeaders.Add("Origin", Origin);
        await Accesso.EntraAsync(c, _mail, email);
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/v1/me", new { nickname = $"{tag}-{Guid.NewGuid():N}"[..12], showName = true, acceptTerms = true, over14 = true })).StatusCode);
        await using var db = _pg.NewDb();
        return (c, await db.Users.Where(u => u.NormalizedEmail == email).Select(u => u.Id).SingleAsync());
    }

    private async Task<Guid> Unit(Guid project, string text, int priority = 1)
    {
        await using var db = _pg.NewDb();
        var u = new Unit { Id = Guid.NewGuid(), ProjectId = project, Text = text, Context = "", Priority = priority, Core = true };
        db.Units.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    private async Task Proposal(Guid unit, Guid author, ProposalStatus status, string text, bool variant)
    {
        await using var db = _pg.NewDb();
        db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unit, LanguageCode = "sdc", Text = text, AuthorId = author, Origin = ProposalOrigin.User,
            Status = status, CreatedAt = DateTimeOffset.UtcNow, Place = variant ? "Sassari" : null, IsVariant = variant, DecidedAt = status == ProposalStatus.Approved ? DateTimeOffset.UtcNow : null });
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> Next(HttpClient c, string slug) => await (await c.GetAsync($"/v1/projects/{slug}/next?language=sdc")).Content.ReadFromJsonAsync<JsonElement>();
    private static async Task<string?> Text(HttpClient c, string slug)
    {
        var j = await Next(c, slug);
        return j.GetProperty("finished").GetBoolean() ? null : j.GetProperty("unit").GetProperty("text").GetString();
    }
    private static async Task Skip(HttpClient c, string slug)
    {
        var j = await Next(c, slug);
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsJsonAsync($"/v1/units/{j.GetProperty("unit").GetProperty("id").GetGuid()}/skip", new { language = "sdc" })).StatusCode);
    }

    [Fact]
    public async Task Due_persone_nella_stessa_lingua_ricevono_parole_diverse_e_chi_richiama_riceve_la_stessa()
    {
        var a1 = await Unit(_variants, "uno", 9); await Unit(_variants, "due", 5); await Unit(_variants, "tre", 1);
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        Assert.Equal("uno", await Text(a, _vSlug));
        Assert.Equal("due", await Text(b, _vSlug));
        Assert.Equal("uno", await Text(a, _vSlug));            // la stessa finché è sua
        Assert.Equal("due", await Text(b, _vSlug));
        Assert.Equal(3, (await Next(a, _vSlug)).GetProperty("remaining").GetInt32());
        _ = a1;
    }

    [Fact]
    public async Task Dopo_cinque_minuti_la_prenotazione_scade()
    {
        await Unit(_variants, "uno", 9); await Unit(_variants, "due", 5);
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        Assert.Equal("uno", await Text(a, _vSlug));
        Assert.Equal("due", await Text(b, _vSlug));
        _clock.Offset = TimeSpan.FromMinutes(4);
        var (c, _) = await SignIn("c");
        Assert.Equal("uno", await Text(c, _vSlug));            // «uno» e «due» sono ancora prenotate: meglio una doppia, la prima, che non toglie niente a nessuno
        _clock.Offset = TimeSpan.FromMinutes(6);
        var (d, _) = await SignIn("d");
        Assert.Equal("uno", await Text(d, _vSlug));            // scadute le prenotazioni di a e b (c non ne ha: ha avuto una doppia): «uno» è libera
        Assert.Equal("due", await Text((await SignIn("e")).Client, _vSlug));      // e d la tiene
    }

    [Fact]
    public async Task Una_doppia_non_toglie_la_prenotazione_a_chi_la_tiene()
    {
        await Unit(_variants, "uno", 9); await Unit(_variants, "due", 5);
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (c, _) = await SignIn("c");
        Assert.Equal("uno", await Text(a, _vSlug));
        Assert.Equal("due", await Text(b, _vSlug));            // un'altra, nessun furto
        Assert.Equal("uno", await Text(c, _vSlug));            // tutte prenotate: c riceve una doppia
        Assert.Equal("uno", await Text(a, _vSlug));            // a ritrova la sua
        Assert.Equal("due", await Text(b, _vSlug));            // e b la sua
        Assert.Equal("uno", await Text(c, _vSlug));            // c, che non tiene niente, riceve ancora una doppia
    }

    [Fact]
    public async Task Saltare_libera_la_prenotazione_e_con_una_parola_sola_si_da_la_doppia()
    {
        await Unit(_variants, "uno", 9); await Unit(_variants, "due", 5);
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        Assert.Equal("uno", await Text(a, _vSlug));
        await Skip(a, _vSlug);
        Assert.Equal("uno", await Text(b, _vSlug));            // liberata
        Assert.Equal("due", await Text(a, _vSlug));            // a ha saltato «uno»
        await Skip(a, _vSlug);
        Assert.Equal("due", await Text(a, _vSlug));            // ripescaggio: «uno» è di b, si preferisce la libera
    }

    [Fact]
    public async Task Se_tutte_le_parole_libere_sono_prenotate_da_altri_se_ne_da_una_prenotata()
    {
        await Unit(_variants, "sola");
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        Assert.Equal("sola", await Text(a, _vSlug));
        Assert.Equal("sola", await Text(b, _vSlug));
    }

    [Fact]
    public async Task All_archivio_una_parola_con_proposta_in_attesa_non_si_propone_mai_e_si_va_dalle_scoperte_alle_approvate_per_numero_di_forme()
    {
        var (x, xId) = await SignIn("x");
        var inAttesa = await Unit(_variants, "in-attesa", 99);
        var due = await Unit(_variants, "due-forme", 50);
        var una = await Unit(_variants, "una-forma", 20);
        await Unit(_variants, "scoperta", 1);
        await Proposal(inAttesa, xId, ProposalStatus.Pending, "x", true);
        await Proposal(due, xId, ProposalStatus.Approved, "a", true); await Proposal(due, xId, ProposalStatus.Approved, "b", true);
        await Proposal(una, xId, ProposalStatus.Approved, "c", true);
        var (y, _) = await SignIn("y");
        Assert.Equal(3, (await Next(y, _vSlug)).GetProperty("remaining").GetInt32());            // la parola in attesa non si conta
        var seen = new List<string?>();
        for (var i = 0; i < 3; i++) { seen.Add(await Text(y, _vSlug)); await Skip(y, _vSlug); }
        Assert.Equal(["scoperta", "una-forma", "due-forme"], seen);
        // finite le altre, solo le saltate: mai quella in attesa
        var again = new HashSet<string?>();
        for (var i = 0; i < 4; i++) { again.Add(await Text(y, _vSlug)); await Skip(y, _vSlug); }
        Assert.DoesNotContain("in-attesa", again);
        _ = x;
    }

    [Fact]
    public async Task Traduci_macondo_prima_le_frasi_libere_poi_quelle_con_proposte_di_altri()
    {
        var (_, xId) = await SignIn("x");
        var conProposta = await Unit(_plain, "con-proposta", 99);
        await Unit(_plain, "libera", 1);
        await Proposal(conProposta, xId, ProposalStatus.Pending, "x", false);
        var (y, _) = await SignIn("y");
        Assert.Equal("libera", await Text(y, _pSlug));
        await Skip(y, _pSlug);
        Assert.Equal("con-proposta", await Text(y, _pSlug));
        Assert.Equal(1, (await Next(y, _pSlug)).GetProperty("proposals").GetArrayLength());
    }
}
