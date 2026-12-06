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
        Assert.Equal(["sdc", "sdn", "src", "sro"], lingue.Select(l => l.Code));
        Assert.Equal(["sdc"], lingue.Where(l => l.OpenForProposals).Select(l => l.Code));
        Assert.True(await db.Projects.AnyAsync(p => p.Slug == "macondo"));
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
    public async Task Unita_e_chiavi_sono_uniche()
    {
        await using var db = pg.NewDb();
        var progetto = await db.Projects.SingleAsync(p => p.Slug == "macondo");
        var testo = "Chiudi " + Guid.NewGuid();
        db.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = testo, Context = "" });
        db.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = testo, Context = "negozio" });
        await db.SaveChangesAsync();   // stesso testo, contesto diverso: ammesso

        await using var db2 = pg.NewDb();
        db2.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = progetto.Id, Text = testo, Context = "" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }
}
