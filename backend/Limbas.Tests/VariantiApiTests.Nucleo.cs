// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Text.Json;
using Limbas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Tests;

/// <summary>Il nucleo delle parole (<see cref="Unit.Core"/>): obiettivo «N di 3000», ordine di /next, conteggio di tutte le parole e ordine della ricerca.</summary>
public partial class VariantiApiTests
{
    private static readonly Guid ArchivioProgetto = new("00000000-0000-0000-0000-00000000a002");

    private readonly List<Guid> _nuove = [];

    /// <summary>Il database è condiviso e l'archivio parte vuoto per gli altri test: le unità create qui si spengono a fine test.</summary>
    private void SpegniLeNuove()
    {
        using var db = _pg.NewDb();
        var ids = _nuove.ToList();
        db.Units.Where(u => ids.Contains(u.Id)).ExecuteUpdate(x => x.SetProperty(u => u.Active, false).SetProperty(u => u.Core, false));
    }

    private async Task<Guid> NuovaUnita(Guid progetto, string testo, int priorita, bool core, string categoria = "nome m")
    {
        await using var db = _pg.NewDb();
        var u = new Unit { Id = Guid.NewGuid(), ProjectId = progetto, Text = testo, Context = categoria, Section = "Nomi", Priority = priorita, Core = core, Active = true };
        db.Units.Add(u);
        await db.SaveChangesAsync();
        _nuove.Add(u.Id);
        return u.Id;
    }

    [Fact]
    public async Task Next_propone_prima_tutto_il_nucleo_anche_se_le_altre_hanno_priorita_piu_alta()
    {
        // Una parola fuori dal nucleo con la priorità più alta di tutte non passa davanti al nucleo.
        var fuori = await NuovaUnita(_varId, "fuori", 5_000_000, core: false);
        var basso = await NuovaUnita(_varId, "basso", 1, core: true);
        var alto = await NuovaUnita(_varId, "alto", 50, core: true);
        var (a, _) = await SignIn("a");

        async Task<Guid> Prossima() => (await J(await a.GetAsync($"/v1/projects/{_var}/next?language=sdc"))).GetProperty("unit").GetProperty("id").GetGuid();
        Assert.Equal(alto, await Prossima());
        await Proposed(a, alto, "[ESEMPIO] alto");
        Assert.Equal(basso, await Prossima());
        await Proposed(a, basso, "[ESEMPIO] basso");
        Assert.Equal(fuori, await Prossima());
    }

    [Fact]
    public async Task Progress_dell_archivio_conta_il_nucleo_e_in_archivio_conta_tutte_le_parole_con_una_forma()
    {
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var anon = NewClient();
        async Task<(int Total, int Approved, int InArchive, int SectionsTotal, int SectionsApproved)> Leggi()
        {
            var l = (await J(await anon.GetAsync("/v1/projects/archivio/progress"))).GetProperty("languages").EnumerateArray().Single(x => x.GetProperty("code").GetString() == "sdc");
            var sezioni = l.GetProperty("sections").EnumerateArray().ToList();
            return (l.GetProperty("total").GetInt32(), l.GetProperty("approved").GetInt32(), l.GetProperty("inArchive").GetInt32(),
                sezioni.Sum(x => x.GetProperty("total").GetInt32()), sezioni.Sum(x => x.GetProperty("approved").GetInt32()));
        }
        var prima = await Leggi();
        var tag = _var;
        var nucleo = await NuovaUnita(ArchivioProgetto, tag + "nucleo", 3, core: true);
        var altra = await NuovaUnita(ArchivioProgetto, tag + "altra", 2, core: false);
        var corso = await NuovaUnita(ArchivioProgetto, tag + "corso", 0, core: false);

        // Le unità nuove contano nel nucleo solo se ne fanno parte: il totale sale di una, le sezioni con lui.
        var dopoUnita = await Leggi();
        Assert.Equal(prima.Total + 1, dopoUnita.Total);
        Assert.Equal(prima.SectionsTotal + 1, dopoUnita.SectionsTotal);

        foreach (var unita in new[] { nucleo, altra, corso })
            Assert.Equal(HttpStatusCode.OK, (await Approve(cur, await Proposed(a, unita, $"[ESEMPIO] {unita:N}"))).StatusCode);
        var dopo = await Leggi();
        Assert.Equal(prima.Approved + 1, dopo.Approved);                        // «N di 3000»: solo il nucleo
        Assert.Equal(prima.SectionsApproved + 1, dopo.SectionsApproved);        // le barre per categoria: idem
        Assert.Equal(prima.InArchive + 3, dopo.InArchive);                      // «N parole nell'archivio»: tutte, anche quella del corso
    }

    [Fact]
    public async Task Ricerca_ordina_uguale_poi_chi_inizia_poi_chi_contiene_con_le_tradotte_prima()
    {
        var t = ("q" + Guid.NewGuid().ToString("N")[..8]);       // lettere e cifre minuscole: la ricerca le normalizza uguali
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        async Task<Guid> Parola(string testo, bool tradotta)
        {
            var id = await NuovaUnita(ArchivioProgetto, testo, 1, core: false);
            if (tradotta) Assert.Equal(HttpStatusCode.OK, (await Approve(cur, await Proposed(a, id, $"[ESEMPIO] {id:N}"))).StatusCode);
            return id;
        }
        // In ordine alfabetico le non tradotte verrebbero prima: l'ordine giusto le mette dopo.
        var contieneNon = await Parola("a" + t + "z", false);
        var contieneTrad = await Parola("b" + t + "z", true);
        var iniziaNon = await Parola(t + "a", false);
        var iniziaTrad = await Parola(t + "b", true);
        var esatta = await Parola(t, false);

        var risposta = await J(await NewClient().GetAsync($"/v1/search?q={t}"));
        var testi = risposta.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("italian").GetString()).ToList();
        Assert.Equal([t, t + "b", t + "a", "b" + t + "z", "a" + t + "z"], testi);
        Assert.Equal(5, risposta.GetProperty("total").GetInt32());
        _ = (contieneNon, contieneTrad, iniziaNon, iniziaTrad, esatta);
    }
}
