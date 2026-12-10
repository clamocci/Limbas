// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Limbas.Tests;

/// <summary>
/// Il genere di un nome sta nell'identità dell'unità (testo + categoria): correggerlo nell'elenco senza una migration spegnerebbe
/// la parola vecchia con le sue forme e ne creerebbe una vuota. La migration cambia la categoria sulla stessa riga.
/// </summary>
[Collection("pg")]
public class GenereDeiNomiTests(PostgresFixture pg)
{
    private const string Prima = "20261210121150_AggiungiUnaParola", Questa = "20261210132352_GenereDeiNomi";

    private static string Elenco()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "data", "archivio", "lemmi-10000.tsv"))) return Path.Combine(d.FullName, "data", "archivio", "lemmi-10000.tsv");
        throw new FileNotFoundException("lemmi-10000.tsv");
    }

    private async Task Carica()
    {
        await using var db = pg.NewDb();
        await new WordLoader(db, new SourceImporter(db, TimeProvider.System)).LoadAsync(Elenco());
    }

    [Fact]
    public async Task Una_parola_col_genere_vecchio_e_una_forma_approvata_dopo_la_correzione_resta_una_sola_accesa_con_la_sua_forma()
    {
        // L'elenco nuovo, poi la migration all'indietro: il database com'era prima della correzione.
        await Carica();
        await using (var db = pg.NewDb()) await db.GetService<IMigrator>().MigrateAsync(Prima);

        Guid informazione, budello;
        await using (var db = pg.NewDb())
        {
            var archivio = await db.Projects.SingleAsync(p => p.Slug == WordLoader.ProjectSlug);
            // Dopo la discesa: «informazione» è maschile e «budello» femminile, com'erano.
            informazione = (await db.Units.SingleAsync(u => u.ProjectId == archivio.Id && u.Text == "informazione" && u.Context == "nome m")).Id;
            budello = (await db.Units.SingleAsync(u => u.ProjectId == archivio.Id && u.Text == "budello" && u.Context == "nome f")).Id;
            foreach (var (unit, forma) in new[] { (informazione, "informatzione-di-prova"), (budello, "budeddu-di-prova") })
            {
                var now = DateTimeOffset.UtcNow;
                var id = Guid.NewGuid();
                db.Proposals.Add(new Proposal { Id = id, UnitId = unit, LanguageCode = "sdc", Text = forma, Origin = ProposalOrigin.Import, Status = ProposalStatus.Approved, CreatedAt = now, DecidedAt = now });
                db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = id, ToStatus = ProposalStatus.Approved, At = now });
            }
            await db.SaveChangesAsync();
        }

        // La correzione: migration, poi `make parole`.
        await using (var db = pg.NewDb()) await db.GetService<IMigrator>().MigrateAsync(Questa);
        await Carica();

        await using var verifica = pg.NewDb();
        var arch = await verifica.Projects.SingleAsync(p => p.Slug == WordLoader.ProjectSlug);
        foreach (var (testo, giusta, sbagliata, id, forma) in new[]
                 { ("informazione", "nome f", "nome m", informazione, "informatzione-di-prova"), ("budello", "nome m", "nome f", budello, "budeddu-di-prova") })
        {
            var righe = await verifica.Units.Where(u => u.ProjectId == arch.Id && u.Text == testo).ToListAsync();
            var unica = Assert.Single(righe);                                   // una sola riga, mai una vuota accanto
            Assert.Equal(id, unica.Id);                                          // la stessa di prima
            Assert.Equal(giusta, unica.Context);
            Assert.True(unica.Active);
            Assert.DoesNotContain(righe, u => u.Context == sbagliata);
            var p = Assert.Single(await verifica.Proposals.Where(x => x.UnitId == id).ToListAsync());
            Assert.Equal(forma, p.Text);
            Assert.Equal(ProposalStatus.Approved, p.Status);
        }
    }

    [Fact]
    public async Task La_migration_non_sposta_la_riga_su_un_doppione()
    {
        await Carica();
        await using (var db = pg.NewDb())
        {
            var arch = await db.Projects.SingleAsync(p => p.Slug == WordLoader.ProjectSlug);
            await db.GetService<IMigrator>().MigrateAsync(Prima);                // «età» torna maschile
            // Esiste già quella col genere giusto: la salita non deve spostare la riga sul doppione.
            db.ChangeTracker.Clear();
            db.Units.Add(new Unit { Id = Guid.NewGuid(), ProjectId = arch.Id, Text = "età", Context = "nome f", Active = false });
            await db.SaveChangesAsync();
            await db.GetService<IMigrator>().MigrateAsync(Questa);
            Assert.Equal(2, await db.Units.CountAsync(u => u.ProjectId == arch.Id && u.Text == "età"));
            Assert.Equal(1, await db.Units.CountAsync(u => u.ProjectId == arch.Id && u.Text == "età" && u.Context == "nome m"));
            // Pulizia: la riga di prova esce, quella vera torna femminile.
            await db.Units.Where(u => u.ProjectId == arch.Id && u.Text == "età" && u.Context == "nome f").ExecuteDeleteAsync();
            await db.GetService<IMigrator>().MigrateAsync(Prima);
            await db.GetService<IMigrator>().MigrateAsync(Questa);
        }
    }
}
