// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Tests;

/// <summary>Spostare sul significato giusto e avvisi in revisione (R4).</summary>
public partial class VariantiApiTests
{
    /// <summary>Un secondo significato della stessa parola italiana.</summary>
    private async Task<Guid> AltroSignificato(Guid unitId, string context)
    {
        await using var db = _pg.NewDb();
        var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == unitId);
        unit.Id = Guid.NewGuid();
        unit.Context = context;
        db.Units.Add(unit);
        await db.SaveChangesAsync();
        return unit.Id;
    }

    private static Task<HttpResponseMessage> Sposta(HttpClient c, Guid id, Guid unit) => c.PostAsJsonAsync($"/v1/proposals/{id}/move", new { unitId = unit });
    private async Task<Guid> Dove(Guid id) { await using var db = _pg.NewDb(); return (await db.Proposals.SingleAsync(p => p.Id == id)).UnitId; }

    [Fact]
    public async Task Una_forma_si_sposta_sul_significato_giusto_con_la_sua_storia()
    {
        await Load(_var, _tokenVar, ("questo", 2, "Nomi"), ("altro", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var unit = await UnitId(_varId, "questo");
        var giusto = await AltroSignificato(unit, "pronome");
        var uno = await Proposed(a, unit, "[ESEMPIO] chistu", "Sorso");
        var due = await Proposed(b, unit, "[ESEMPIO] chistu", "Sassari");

        var coda = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_var}&focus={uno}"));
        Assert.Equal(giusto, coda.GetProperty("unit").GetProperty("meanings")[0].GetProperty("id").GetGuid());

        Assert.Equal(HttpStatusCode.Forbidden, (await a.PostAsJsonAsync($"/v1/proposals/{uno}/move", new { unitId = giusto })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Sposta(cur, uno, await UnitId(_varId, "altro"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Sposta(cur, uno, unit)).StatusCode);

        // In attesa si sposta da sola.
        Assert.Equal(HttpStatusCode.NoContent, (await Sposta(cur, uno, giusto)).StatusCode);
        Assert.Equal(giusto, await Dove(uno));
        Assert.Equal(unit, await Dove(due));

        // Approvate: tutte le righe della stessa grafia vanno insieme, e la decisione non si annulla più.
        Assert.Equal(HttpStatusCode.NoContent, (await Sposta(cur, uno, unit)).StatusCode);
        await Approve(cur, uno);
        await Approve(cur, due);
        Assert.Equal(HttpStatusCode.NoContent, (await Sposta(cur, uno, giusto)).StatusCode);
        Assert.Equal(giusto, await Dove(uno));
        Assert.Equal(giusto, await Dove(due));
        Assert.Equal(HttpStatusCode.Conflict, (await cur.PostAsync($"/v1/proposals/{due}/undo", null)).StatusCode);

        var storia = await J(await cur.GetAsync($"/v1/proposals/{uno}/history"));
        Assert.Contains(storia.GetProperty("events").EnumerateArray(), e => e.GetProperty("what").GetString() == "moved");
        await using var db = _pg.NewDb();
        Assert.Contains(db.StaffActions.ToList(), x => x.Kind == StaffActionKinds.MeaningMoved);
    }

    [Fact]
    public async Task Non_si_sposta_sopra_una_forma_che_c_e_gia()
    {
        await Load(_var, _tokenVar, ("questo", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var unit = await UnitId(_varId, "questo");
        var giusto = await AltroSignificato(unit, "pronome");
        var uno = await Proposed(a, unit, "[ESEMPIO] chistu", "Sorso");
        await Proposed(a, giusto, "[esempio] CHISTU", "Sorso");

        var res = await Sposta(cur, uno, giusto);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("duplicate_variant", (await J(res)).GetProperty("error").GetString());
        Assert.Equal(unit, await Dove(uno));
    }

    [Fact]
    public async Task La_coda_avvisa_di_quasi_doppioni_paese_di_un_altra_lingua_e_testo_strano()
    {
        await Load(_var, _tokenVar, ("acqua", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var unit = await UnitId(_varId, "acqua");
        await Proposed(a, unit, "[ESEMPIO] abba", "Sorso");
        await Proposed(b, unit, "[ESEMPIO] àbba / eba", "Porto Torres");
        await Proposed(b, unit, "[ESEMPIO] àbba", "Porto Torres");
        // Proposte vecchie, scritte prima che paese e lingua dovessero combaciare: il server oggi non le accetterebbe.
        await using (var db = _pg.NewDb()) await db.Proposals.Where(p => p.UnitId == unit && p.Place == "Porto Torres").ExecuteUpdateAsync(u => u.SetProperty(p => p.Place, "Nuoro"));

        var coda = await J(await cur.GetAsync($"/v1/review?language=sdc&project={_var}"));
        JsonElement P(string testo) => coda.GetProperty("proposals").EnumerateArray().Single(p => p.GetProperty("text").GetString() == testo);
        Assert.Equal("[ESEMPIO] abba", P("[ESEMPIO] àbba").GetProperty("near")[0].GetString());
        Assert.Equal("nuorese", P("[ESEMPIO] àbba").GetProperty("placeLanguage").GetString());
        Assert.Equal(JsonValueKind.Null, P("[ESEMPIO] abba").GetProperty("placeLanguage").ValueKind);
        Assert.Equal("several_forms", P("[ESEMPIO] àbba / eba").GetProperty("warnings")[0].GetString());
        Assert.False(P("[ESEMPIO] abba").GetProperty("placeUnknown").GetBoolean());
    }
}
