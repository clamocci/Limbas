// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Limbas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Tests;

/// <summary>Elenco, storia, correzione dopo l'approvazione e motivi pronti (R2).</summary>
public partial class VariantiApiTests
{
    private static List<string> Testi(JsonElement items) => items.EnumerateArray().Select(i => i.GetProperty("text").GetString()!).ToList();

    [Fact]
    public async Task Elenco_per_stato_progetto_paese_e_riepilogo_solo_per_i_curatori_della_lingua()
    {
        await Load(_var, _tokenVar, ("sole", 2, "Nomi"), ("luna", 1, "Nomi"));
        await Load(_std, _tokenStd, ("Salva", 1, "Home"));
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var primo = await Proposed(a, await UnitId(_varId, "sole"), "[ESEMPIO] elenco uno", "Sorso");
        await Proposed(a, await UnitId(_varId, "luna"), "[ESEMPIO] elenco due", "Sassari");
        await Proposed(a, await UnitId(_stdId, "Salva"), "[ESEMPIO] elenco tre");
        await Approve(cur, primo);

        Assert.Equal(HttpStatusCode.Forbidden, (await a.GetAsync("/v1/review/list?language=sdc")).StatusCode);
        var attesa = await J(await cur.GetAsync($"/v1/review/list?language=sdc&project={_var}"));
        Assert.Equal(["[ESEMPIO] elenco due"], Testi(attesa.GetProperty("items")));
        Assert.Equal(1, attesa.GetProperty("counts").GetProperty("approved").GetInt32());
        var approvate = await J(await cur.GetAsync($"/v1/review/list?language=sdc&status=approved&project={_var}&place=Sorso"));
        Assert.Equal(["[ESEMPIO] elenco uno"], Testi(approvate.GetProperty("items")));
        var macondo = await J(await cur.GetAsync($"/v1/review/list?language=sdc&project={_std}"));
        Assert.Equal(["[ESEMPIO] elenco tre"], Testi(macondo.GetProperty("items")));
        Assert.Contains("Sassari", attesa.GetProperty("places").EnumerateArray().Select(p => p.GetString()));

        var riepilogo = await J(await cur.GetAsync("/v1/review/summary"));
        Assert.Equal(2, riepilogo.GetProperty("languages")[0].GetProperty("pending").GetInt32());
        Assert.Equal(1, riepilogo.GetProperty("decidedToday").GetInt32());
    }

    [Fact]
    public async Task La_storia_segue_la_forma_e_la_correzione_dopo_l_approvazione_sostituisce_la_grafia()
    {
        await Load(_var, _tokenVar, ("mare", 1, "Nomi"));
        var (a, _) = await SignIn("a");
        var (b, _) = await SignIn("b");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var unit = await UnitId(_varId, "mare");
        var uno = await Proposed(a, unit, "[ESEMPIO] mari", "Sorso");
        var due = await Proposed(b, unit, "[ESEMPIO] mari", "Sassari");
        await Approve(cur, uno);
        await Approve(cur, due);

        Assert.Equal(HttpStatusCode.Forbidden, (await a.PostAsJsonAsync($"/v1/proposals/{uno}/correct", new { text = "[ESEMPIO] mare" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.GetAsync($"/v1/proposals/{uno}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await cur.PostAsJsonAsync($"/v1/proposals/{uno}/correct", new { text = "[ESEMPIO] mari" })).StatusCode);
        var res = await cur.PostAsJsonAsync($"/v1/proposals/{uno}/correct", new { text = "[ESEMPIO] màri" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var nuova = Guid.Parse((await J(res)).GetProperty("approvedId").GetString()!);

        await using (var db = _pg.NewDb())
        {
            var vive = await db.Proposals.Where(p => p.UnitId == unit && p.Status == ProposalStatus.Approved).ToListAsync();
            Assert.Equal(2, vive.Count);                                            // un rigo per paese, tutti con la grafia nuova
            Assert.All(vive, p => Assert.Equal("[ESEMPIO] màri", p.Text));
            Assert.Equal(new[] { uno, due }.OrderBy(x => x), vive.Select(p => p.OriginalProposalId!.Value).OrderBy(x => x));
            Assert.Contains(db.StaffActions.ToList(), x => x.Kind == StaffActionKinds.FormCorrected && x.Detail!.Contains("màri"));
        }
        Assert.Equal(ProposalStatus.Superseded, await Status(uno));

        var storia = await J(await cur.GetAsync($"/v1/proposals/{nuova}/history"));
        var cosa = storia.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("what").GetString()).ToList();
        Assert.Equal(2, cosa.Count(x => x == "proposed"));
        Assert.Equal(2, cosa.Count(x => x == "approved"));
        Assert.Equal(2, cosa.Count(x => x == "corrected"));
        Assert.DoesNotContain("superseded", cosa);
        Assert.Equal("[ESEMPIO] màri", storia.GetProperty("text").GetString());
        Assert.True(storia.GetProperty("canCorrect").GetBoolean());
    }

    [Fact]
    public async Task La_correzione_dopo_l_approvazione_vale_anche_dove_c_e_una_sola_approvata()
    {
        await Load(_std, _tokenStd, ("Annulla", 1, "Home"));
        var (a, _) = await SignIn("a");
        var (cur, _) = await SignIn("cur", ["sdc"]);
        var unit = await UnitId(_stdId, "Annulla");
        var uno = await Proposed(a, unit, "[ESEMPIO] annudda");
        await Approve(cur, uno);
        Assert.Equal(HttpStatusCode.OK, (await cur.PostAsJsonAsync($"/v1/proposals/{uno}/correct", new { text = "[ESEMPIO] annulla" })).StatusCode);
        await using var db = _pg.NewDb();
        Assert.Equal("[ESEMPIO] annulla", (await db.Proposals.SingleAsync(p => p.UnitId == unit && p.Status == ProposalStatus.Approved)).Text);
    }

    [Fact]
    public async Task La_coda_non_offre_le_proprie_proposte_se_c_e_un_altro_curatore_ma_dall_elenco_si_aprono()
    {
        await Load(_var, _tokenVar, ("vento", 1, "Nomi"));
        var (primo, _) = await SignIn("c1", ["sdc"]);
        var (secondo, _) = await SignIn("c2", ["sdc"]);
        var mia = await Proposed(primo, await UnitId(_varId, "vento"), "[ESEMPIO] bentu");

        var coda = await J(await primo.GetAsync($"/v1/review?language=sdc&project={_var}"));
        Assert.True(coda.GetProperty("finished").GetBoolean());
        var scelta = await J(await primo.GetAsync($"/v1/review?language=sdc&project={_var}&focus={mia}"));
        Assert.True(scelta.GetProperty("proposals")[0].GetProperty("blocked").GetBoolean());
        var altrui = await J(await secondo.GetAsync($"/v1/review?language=sdc&project={_var}"));
        Assert.False(altrui.GetProperty("proposals")[0].GetProperty("blocked").GetBoolean());
        var elenco = await J(await primo.GetAsync($"/v1/review/list?language=sdc&project={_var}&author=me"));
        Assert.True(elenco.GetProperty("items")[0].GetProperty("blocked").GetBoolean());
    }

    [Fact]
    public async Task I_motivi_pronti_li_scrivono_i_curatori_e_un_elenco_vuoto_torna_a_quelli_di_partenza()
    {
        var (cur, _) = await SignIn("cur", ["sdn"]);
        var (altro, _) = await SignIn("altro", ["sdc"]);
        var partenza = await J(await cur.GetAsync("/v1/review/reasons?language=sdn"));
        Assert.False(partenza.GetProperty("custom").GetBoolean());
        Assert.Contains("del gallurese", partenza.GetProperty("items")[1].GetProperty("text").GetString());

        var nuovi = new { language = "sdn", items = new[] { new { label = "[ESEMPIO]", text = "[ESEMPIO] motivo" } } };
        Assert.Equal(HttpStatusCode.Forbidden, (await altro.PutAsJsonAsync("/v1/review/reasons", nuovi)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await cur.PutAsJsonAsync("/v1/review/reasons", new { language = "sdn", items = new[] { new { label = "", text = "x" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await cur.PutAsJsonAsync("/v1/review/reasons", nuovi)).StatusCode);
        var dopo = await J(await cur.GetAsync("/v1/review/reasons?language=sdn"));
        Assert.True(dopo.GetProperty("custom").GetBoolean());
        Assert.Equal(1, dopo.GetProperty("items").GetArrayLength());

        Assert.Equal(HttpStatusCode.NoContent, (await cur.PutAsJsonAsync("/v1/review/reasons", new { language = "sdn", items = Array.Empty<object>() })).StatusCode);
        Assert.False((await J(await cur.GetAsync("/v1/review/reasons?language=sdn"))).GetProperty("custom").GetBoolean());
    }
}
