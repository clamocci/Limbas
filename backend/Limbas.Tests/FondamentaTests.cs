// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using Limbas.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Limbas.Tests;

[Collection("pg")]
public class FondamentaTests(PostgresFixture pg)
{
    [Fact]
    public async Task Health_risponde_ok_con_database_raggiungibile()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString })));
        var res = await factory.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("ok", (await res.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["status"]);
    }

    [Fact]
    public async Task Health_risponde_503_se_il_database_non_c_e()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:LimbasDb"] = "Host=localhost;Port=1;Database=x;Username=x;Password=x;Timeout=1" })));
        var res = await factory.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
    }

    [Fact]
    public async Task Il_seed_crea_le_lingue_e_il_progetto_macondo()
    {
        await using var db = pg.NewDb();
        var lingue = await db.Languages.OrderBy(l => l.Code).ToListAsync();
        Assert.Equal(["algherese", "nuorese", "sdc", "sdn", "src", "sro", "tabarchino"], lingue.Select(l => l.Code).Order(StringComparer.Ordinal));
        Assert.Equal(["Algherese", "Gallurese", "Sardo campidanese", "Sardo logudorese", "Sardo nuorese", "Sassarese", "Tabarchino"],
            lingue.Select(l => l.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["algherese", "nuorese", "tabarchino"], lingue.Where(l => l.Iso6393 == null).Select(l => l.Code).Order(StringComparer.Ordinal));
        Assert.Equal(["sdc"], lingue.Where(l => l.OpenForProposals).Select(l => l.Code));
        Assert.False((await db.Projects.SingleAsync(p => p.Slug == "macondo")).AllLanguages);
        Assert.True((await db.Projects.SingleAsync(p => p.Slug == "archivio")).AllLanguages);
    }

    [Fact]
    public async Task Il_database_impone_una_sola_proposta_approvata_per_unita_e_lingua()
    {
        await using var db = pg.NewDb();
        var progetto = await db.Projects.SingleAsync(p => p.Slug == "macondo");
        var unita = new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = "Ciao " + Guid.NewGuid() };
        db.Units.Add(unita);
        Proposal Nuova(ProposalStatus s) => new()
        {
            Id = Guid.NewGuid(), UnitId = unita.Id, LanguageCode = "sdc", Text = "ESEMPIO",
            Origin = ProposalOrigin.Import, Status = s, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Proposals.AddRange(Nuova(ProposalStatus.Approved), Nuova(ProposalStatus.Pending), Nuova(ProposalStatus.Pending));
        await db.SaveChangesAsync();   // una approvata + più in attesa: ammesso

        db.Proposals.Add(Nuova(ProposalStatus.Approved));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Le_unita_sono_uniche_per_testo_e_contesto_anche_con_testi_lunghi()
    {
        await using var db = pg.NewDb();
        var progetto = await db.Projects.SingleAsync(p => p.Slug == "macondo");
        var lungo = new string('a', 5000) + Guid.NewGuid();   // oltre il limite di un indice btree sul testo
        db.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = lungo, Context = "" });
        db.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = lungo, Context = "negozio" });
        await db.SaveChangesAsync();   // stesso testo, contesto diverso: ammesso

        await using var db2 = pg.NewDb();
        db2.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = lungo, Context = "" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task Il_contesto_non_e_mai_null_e_di_base_e_vuoto()
    {
        await using var db = pg.NewDb();
        var progetto = await db.Projects.SingleAsync(p => p.Slug == "macondo");
        var testo = "Ctx " + Guid.NewGuid();
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO limbas.units (\"Id\",\"ProjectId\",\"Text\",\"Context\",\"Priority\",\"Active\") VALUES (gen_random_uuid(), {0}, {1}, NULL, 0, true)",
            progetto.Id, testo));
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO limbas.units (\"Id\",\"ProjectId\",\"Text\",\"Priority\",\"Active\") VALUES (gen_random_uuid(), {0}, {1}, 0, true)",
            progetto.Id, testo);
        Assert.Equal("", (await db.Units.SingleAsync(u => u.Text == testo)).Context);
    }

    [Fact]
    public async Task Le_chiavi_sono_uniche_per_progetto_app_e_chiave()
    {
        await using var db = pg.NewDb();
        var progetto = await db.Projects.SingleAsync(p => p.Slug == "macondo");
        var chiave = "K." + Guid.NewGuid();
        var u1 = new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = "Uno " + Guid.NewGuid() };
        var u2 = new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = "Due " + Guid.NewGuid() };
        u1.Keys.Add(new UnitKey { Id = Guid.NewGuid(), ProjectId = progetto.Id, App = "ionic", Key = chiave });
        u1.Keys.Add(new UnitKey { Id = Guid.NewGuid(), ProjectId = progetto.Id, App = "webapp", Key = chiave });
        db.Units.AddRange(u1, u2);
        await db.SaveChangesAsync();   // stessa chiave in app diverse: ammesso

        await using var db2 = pg.NewDb();
        db2.UnitKeys.Add(new UnitKey { Id = Guid.NewGuid(), UnitId = u2.Id, ProjectId = progetto.Id, App = "ionic", Key = chiave });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task Una_chiave_non_puo_avere_un_progetto_diverso_da_quello_della_sua_unita()
    {
        await using var db = pg.NewDb();
        var macondo = await db.Projects.SingleAsync(p => p.Slug == "macondo");
        var altro = new Project { Id = Guid.NewGuid(), Slug = "altro-" + Guid.NewGuid().ToString("N")[..8], Name = "Altro" };
        var unita = new Unit { Id = Guid.NewGuid(), ProjectId = macondo.Id, Text = "P " + Guid.NewGuid() };
        db.AddRange(altro, unita);
        await db.SaveChangesAsync();

        await using var db2 = pg.NewDb();
        db2.UnitKeys.Add(new UnitKey { Id = Guid.NewGuid(), UnitId = unita.Id, ProjectId = altro.Id, App = "x", Key = "y" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task L_email_e_unica_senza_badare_a_maiuscole_e_spazi()
    {
        await using var db = pg.NewDb();
        var n = Guid.NewGuid().ToString("N")[..8];
        db.Users.Add(new User { Id = Guid.NewGuid(), Email = $"Maria.{n}@esempio.it", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await using var db2 = pg.NewDb();
        db2.Users.Add(new User { Id = Guid.NewGuid(), Email = $"  MARIA.{n}@Esempio.IT ", CreatedAt = DateTimeOffset.UtcNow });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task Non_si_cancella_un_unita_che_ha_proposte()
    {
        await using var db = pg.NewDb();
        var progetto = await db.Projects.SingleAsync(p => p.Slug == "macondo");
        var unita = new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = "Del " + Guid.NewGuid() };
        db.Units.Add(unita);
        db.Proposals.Add(new Proposal { Id = Guid.NewGuid(), UnitId = unita.Id, LanguageCode = "sdc", Text = "ESEMPIO",
            Origin = ProposalOrigin.Import, Status = ProposalStatus.Approved, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await using var db2 = pg.NewDb();
        db2.Units.Remove(await db2.Units.SingleAsync(u => u.Id == unita.Id));
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());   // D3: mai cancellata
    }
}
