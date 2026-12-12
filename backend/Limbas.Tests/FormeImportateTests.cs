// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Macondo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Limbas.Tests;

/// <summary>Le forme importate: fonte e licenza per riga, il cancello sulle riservate, l'attribuzione nell'API pubblica.</summary>
[Collection("pg")]
public class FormeImportateTests(PostgresFixture pg)
{
    private static readonly string Archivio = Cartella();
    private static readonly string[] Lingue = ["src", "sro", "nuorese", "sdc", "sdn", "algherese", "tabarchino"];

    private static string Cartella()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "data", "archivio", "lemmi-10000.tsv"))) return Path.Combine(d.FullName, "data", "archivio");
        throw new DirectoryNotFoundException("data/archivio");
    }

    private static string File_(string lingua) => Path.Combine(Archivio, "wikimedia", lingua + ".tsv");

    private async Task<T> WithLoader<T>(Func<WordLoader, Task<T>> run)
    {
        await using var db = pg.NewDb();
        var loader = new WordLoader(db, new SourceImporter(db, TimeProvider.System));
        await loader.LoadAsync(Path.Combine(Archivio, "lemmi-10000.tsv"));
        return await run(loader);
    }

    /// <summary>La collezione condivide il database: ogni prova parte senza le forme importate dell'archivio.</summary>
    private async Task Pulisci()
    {
        await using var db = pg.NewDb();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TEMP TABLE via AS SELECT "Id" FROM limbas.proposals WHERE "License" IS NOT NULL;
            DELETE FROM limbas.proposal_events WHERE "ProposalId" IN (SELECT "Id" FROM via);
            DELETE FROM limbas.proposals WHERE "Id" IN (SELECT "Id" FROM via) AND "OriginalProposalId" IS NOT NULL;
            DELETE FROM limbas.proposals WHERE "Id" IN (SELECT "Id" FROM via);
            DROP TABLE via;
            """);
    }

    [Fact]
    public async Task I_sette_file_entrano_con_fonte_indirizzo_e_licenza_e_il_rilancio_non_aggiunge_niente()
    {
        await Pulisci();
        foreach (var lingua in Lingue)
        {
            var righe = File.ReadAllLines(File_(lingua)).Skip(1).Select(l => l.Split('\t')).ToList();
            var prima = await WithLoader(l => l.LoadFormsAsync(File_(lingua), lingua));
            var seconda = await WithLoader(l => l.LoadFormsAsync(File_(lingua), lingua));
            Assert.Equal(0, prima.Skipped);
            Assert.Equal(righe.Count, prima.Added + prima.AlreadyThere);
            Assert.Equal(0, seconda.Added);

            await using var db = pg.NewDb();
            var forme = await (from p in db.Proposals
                               join u in db.Units on p.UnitId equals u.Id
                               where p.LanguageCode == lingua && p.License == FormLicenses.CcBySa
                               select new { u.Text, u.Context, Forma = p.Text, p.Source, p.SourceUrl, p.AuthorId, p.CuratorId }).ToListAsync();
            Assert.Equal(prima.Added, forme.Count);
            // Niente corretto o inventato: ogni forma è una riga del suo file, con la sua fonte.
            var attese = righe.Select(r => (r[0], r[1], r[2].Normalize(), r[4], r[5])).ToHashSet();
            Assert.All(forme, f => Assert.Contains((f.Text, f.Context, f.Forma, f.Source!, f.SourceUrl!), attese));
            Assert.All(forme, f => { Assert.Null(f.AuthorId); Assert.Null(f.CuratorId); });
        }
    }

    [Theory]
    [InlineData("lemma\tcategoria\tforma\tpagina\ncasa\tnome f\tdomu\t", "sdc")]              // quattro colonne senza pagina
    [InlineData("lemma\tcategoria\tforma\tpagina\ncasa\tnome f\tdomu\t12", "sro")]            // il volume è solo sassarese
    [InlineData("lemma\tcategoria\tforma\tpagina\tfonte\tindirizzo\ncasa\tnome f\tdomu\t\tWikizionario sardo\t", "sro")]
    [InlineData("lemma\tcategoria\tforma\tpagina\tfonte\tindirizzo\ncasa\tnome f\tdomu\t\tWikizionario sardo\thttps://example.org/domu", "sro")]
    [InlineData("lemma\tcategoria\tforma\tpagina\tfonte\tindirizzo\ncasa\tnome f\tdomu\t\tUn dizionario\thttps://incubator.wikimedia.org/wiki/Wt/sc/domo", "sro")]
    [InlineData("lemma\tcategoria\tforma\tpagina\tfonte\tindirizzo\ncasa\tnome f\tdomu\t\tWikizionario italiano, traduzioni\thttps://it.wiktionary.org/wiki/casa", "sro")]
    [InlineData("lemma\tcategoria\tforma\tpagina\tfonte\tindirizzo\ncasa\tnome f\tdomu\t\tWikizionario sardo | Wikizionario italiano\thttps://incubator.wikimedia.org/wiki/Wt/sc/domo | https://it.wiktionary.org/wiki/casa", "sro")]
    public async Task Un_file_senza_attribuzione_certa_si_rifiuta(string testo, string lingua)
    {
        var path = Path.GetTempFileName();
        await File.WriteAllTextAsync(path, testo);
        var e = await Assert.ThrowsAsync<SourceException>(() => WithLoader(l => l.LoadFormsAsync(path, lingua)));
        Assert.Equal("invalid_payload", e.Code);
    }

    [Fact]
    public async Task Le_riservate_si_fermano_in_produzione_si_escludono_e_non_si_confondono()
    {
        await Pulisci();
        var volume = Path.GetFullPath(Path.Combine(Archivio, "..", "..", "backend", "Limbas.Tests", "Fixtures", "forme-riservate-prova.tsv"));   // 4 righe inventate, formato del volume riservato
        var e = await Assert.ThrowsAsync<SourceException>(() => WithLoader(l => l.LoadFormsAsync(volume, "sdc", allowReserved: false)));
        Assert.Equal("reserved_not_allowed", e.Code);

        // Un file libero con una grafia che sta anche nel volume.
        var libero = Path.GetTempFileName();
        await File.WriteAllTextAsync(libero, "lemma\tcategoria\tforma\tpagina\tfonte\tindirizzo\n"
            + "cavallo\tnome m\tcabaddu\t\tWikizionario sardo in Incubator, prova\thttps://incubator.wikimedia.org/wiki/Wt/sc/caddu\n");
        var riservate = await WithLoader(l => l.LoadFormsAsync(volume, "sdc"));
        Assert.Equal(0, (await WithLoader(l => l.LoadFormsAsync(libero, "sdc"))).Added);     // il volume la copre

        // Un database con le riservate dentro non va in rete.
        Dictionary<string, string?> config = new() { ["ConnectionStrings:LimbasDb"] = pg.ConnectionString, ["Database:MigrateOnStartup"] = "true", ["Web:BaseUrl"] = "https://limbas.example" };
        WebApplicationFactory<Program> Produzione(Dictionary<string, string?> c) => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            foreach (var x in c) b.UseSetting(x.Key, x.Value);
        });
        using (var ferma = Produzione(config))
            Assert.Contains("riservata", Assert.Throws<InvalidOperationException>(() => ferma.CreateClient()).Message);
        using (var permesso = Produzione(new(config) { ["Publication:AllowReservedForms"] = "true" }))
            permesso.CreateClient();

        await using (var db = pg.NewDb())
        {
            Assert.Equal(riservate.Added, await ReservedForms.ExcludeAsync(db));
            Assert.Equal(0, await ReservedForms.CountAsync(db));
        }
        using (var parte = Produzione(config)) parte.CreateClient();

        // Rilanciando, la grafia che il volume copriva rientra con la sua fonte libera.
        Assert.Equal(1, (await WithLoader(l => l.LoadFormsAsync(libero, "sdc"))).Added);

        // Il Wikizionario italiano rimasto in un database non va in rete, permesso del volume o no.
        await using (var db = pg.NewDb())
        {
            var riga = await db.Proposals.SingleAsync(p => p.License == FormLicenses.CcBySa && p.Status == ProposalStatus.Approved && p.LanguageCode == "sdc");
            riga.SourceUrl = "https://it.wiktionary.org/wiki/cavallo";
            await db.SaveChangesAsync();
        }
        using (var ferma = Produzione(new(config) { ["Publication:AllowReservedForms"] = "true" }))
            Assert.Throws<InvalidOperationException>(() => ferma.CreateClient());
        await using (var db = pg.NewDb()) Assert.Equal(1, await ReservedForms.ExcludeAsync(db));
        using (var parte = Produzione(config)) parte.CreateClient();
    }

    [Fact]
    public async Task Archivio_e_pagina_della_parola_portano_l_attribuzione()
    {
        await Pulisci();
        await WithLoader(l => l.LoadFormsAsync(File_("algherese"), "algherese"));
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:LimbasDb", pg.ConnectionString);
            b.UseSetting("Public:CacheSeconds", "0");
        });
        var c = factory.CreateClient();

        static void Verifica(JsonElement forma)
        {
            var credit = forma.GetProperty("credit");
            Assert.Equal(FormLicenses.CcBySa, credit.GetProperty("license").GetString());
            Assert.False(credit.GetProperty("reviewed").GetBoolean());
            Assert.StartsWith("https://ca.wiktionary.org/", credit.GetProperty("sources")[0].GetProperty("url").GetString());
            Assert.StartsWith("Wikizionario catalano", credit.GetProperty("sources")[0].GetProperty("name").GetString());
        }
        var parola = await c.GetFromJsonAsync<JsonElement>("/v1/word?it=ciao");
        Verifica(parola.GetProperty("results")[0].GetProperty("forms").EnumerateArray().Single(f => f.GetProperty("text").GetString() == "txau"));
        var archivio = await c.GetFromJsonAsync<JsonElement>("/v1/archive");
        Verifica(archivio.GetProperty("words").EnumerateArray().Single(w => w.GetProperty("italian").GetString() == "ciao")
            .GetProperty("forms").EnumerateArray().Single(f => f.GetProperty("text").GetString() == "txau"));
    }
}
