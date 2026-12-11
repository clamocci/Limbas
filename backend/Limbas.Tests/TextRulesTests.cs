// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;

namespace Limbas.Tests;

public class TextRulesTests
{
    [Theory]
    [InlineData("Ciao {{name}}", "[ESEMPIO] Ciao {{name}}")]
    [InlineData("{{from}} ti ha scritto: {{text}}", "[ESEMPIO] {{text}} da {{from}}")]                  // ordine libero
    [InlineData("Ciao {{ name }}", "[ESEMPIO] {{ name }}")]                                            // stessa forma dell'italiano
    [InlineData("Premi <Invio", "[ESEMPIO] Premi <Invio")]                                              // "<" già nell'italiano, uguale
    [InlineData("<b>a</b> <i>b</i>", "[ESEMPIO] <i>b</i> <b>a</b>")]                                    // tag in ordine libero
    [InlineData("Leggi le <b>novità</b>", "[ESEMPIO] <b>novità</b> qui")]
    [InlineData("A<br>B", "[ESEMPIO] A<br>B")]
    [InlineData("<a href=\"/x\">Vai</a>", "[ESEMPIO] <a  href=\"/x\">Vai</a>")]                         // spazi nel tag
    public void Testi_validi_passano(string it, string tr) => Assert.True(TextRules.Check(it, tr).Ok);

    [Theory]
    [InlineData("Ciao", "")]
    [InlineData("Ciao", "   ")]
    public void Il_testo_vuoto_non_passa(string it, string tr) => Assert.Contains("empty", TextRules.Check(it, tr).Errors);

    [Theory]
    [InlineData("Ciao", " ESEMPIO")]
    [InlineData("Ciao", "ESEMPIO ")]
    [InlineData("Ciao", "ESEMPIO\n")]
    [InlineData("Totale: ", "ESEMPIO")]          // l'italiano ha lo spazio finale: va mantenuto
    [InlineData(" Totale", "ESEMPIO ")]
    public void Gli_spazi_ai_lati_devono_essere_uguali_a_quelli_dell_italiano(string it, string tr) =>
        Assert.Contains("surrounding_whitespace", TextRules.Check(it, tr).Errors);

    [Theory]
    [InlineData("Totale: ", "ESEMPIO: ")]
    [InlineData(" Totale", " ESEMPIO")]
    [InlineData("Ciao", "ESEMPIO")]
    public void Gli_stessi_spazi_ai_lati_passano(string it, string tr) => Assert.True(TextRules.Check(it, tr).Ok);

    [Theory]
    [InlineData("Ciao {{name}}", "ESEMPIO")]                              // manca
    [InlineData("Ciao {{name}}", "ESEMPIO {{name}} {{name}}")]            // in più (numero diverso)
    [InlineData("Ciao {{name}}", "ESEMPIO {{nome}}")]                     // nome diverso
    [InlineData("Ciao", "ESEMPIO {{name}}")]                              // non c'era
    [InlineData("{{a}} {{b}}", "ESEMPIO {{a}} {{a}}")]                    // stessi nomi ma numero sbagliato
    [InlineData("Ciao {{name}}", "ESEMPIO {{ name }}")]                   // forma diversa: l'app non la riconoscerebbe
    [InlineData("Ciao {{name}}", "ESEMPIO {{  name   }}")]
    [InlineData("Ciao {{name}}", "ESEMPIO {{{name}}}")]                   // graffe in più
    [InlineData("Ciao {{name}}", "ESEMPIO {{na{{name}}me}}")]
    [InlineData("Ciao {{name}}", "ESEMPIO {{name}} {{")]
    public void I_segnaposto_devono_essere_gli_stessi_nello_stesso_numero(string it, string tr) =>
        Assert.Contains("placeholders_mismatch", TextRules.Check(it, tr).Errors);

    [Theory]
    [InlineData("Leggi le <b>novità</b>", "ESEMPIO novità")]                            // tag tolti
    [InlineData("Leggi le <b>novità</b>", "ESEMPIO <i>novità</i>")]                    // tag diversi
    [InlineData("Ciao", "ESEMPIO <script>x</script>")]                                  // tag aggiunti
    [InlineData("<a href=\"/x\">Vai</a>", "ESEMPIO <a href=\"/y\">Vai</a>")]            // attributo diverso
    [InlineData("<a href=\"/x\">Vai</a>", "ESEMPIO <a href=\"/x\" onclick=\"x()\">Vai</a>")]
    [InlineData("Ciao", "ESEMPIO <img src=x onerror=alert(1)")]                         // "<" non chiuso
    [InlineData("Ciao", "ESEMPIO <!-- x")]
    [InlineData("Ciao <!-- nota --> <b>x</b>", "ESEMPIO <img src=x onerror=alert(1)//<b>x</b>")]        // "<" già nell'italiano: non basta
    [InlineData("Premi <Invio", "ESEMPIO <img src=x onerror=alert(1)//")]
    [InlineData("<a title=\"a>b\">x</a>", "ESEMPIO <a title=\"a>\" onmouseover=\"alert(1)\">x</a>")]   // ">" dentro un attributo
    [InlineData("<b>x</b>", "ESEMPIO </b>x<b>")]                                                         // annidamento rotto
    [InlineData("<b>x</b>", "ESEMPIO <B>x</B>")]                                                          // maiuscole diverse = tag diverso
    public void Gli_html_devono_essere_identici_all_italiano(string it, string tr) =>
        Assert.Contains("html_mismatch", TextRules.Check(it, tr).Errors);

    [Fact]
    public void Il_testo_si_normalizza_in_NFC()
    {
        var decomposto = "ESEMPIO é";                // e + accento combinante
        var check = TextRules.Check("Ciao", decomposto);
        Assert.True(check.Ok);
        Assert.Equal("ESEMPIO é", check.Normalized);
    }

    [Fact]
    public void Un_testo_molto_piu_lungo_dell_italiano_da_un_avviso_non_un_errore()
    {
        var check = TextRules.Check("Ciao", new string('a', 100));
        Assert.True(check.Ok);
        Assert.Contains("much_longer_than_source", check.Warnings);
    }

    // Un testo costruito per far lavorare le espressioni regolari: «<a» seguito da tanti « b<a».
    private static string Ostile(int lunghezza) => "<a" + string.Concat(Enumerable.Repeat(" b<a", lunghezza / 4));

    [Fact]
    public void Un_testo_ostile_da_un_megabyte_e_rifiutato_per_lunghezza_in_pochi_millisecondi()
    {
        var testo = Ostile(1_000_000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var check = TextRules.Check("Ciao", testo);
        sw.Stop();
        Assert.Contains("too_long", check.Errors);
        Assert.True(sw.ElapsedMilliseconds < 200, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Un_testo_ostile_entro_il_limite_non_fa_lavorare_a_lungo_le_espressioni()
    {
        // Il limite dipende dall'italiano: con un'origine lunga ammette testi grandi, e le espressioni devono restare lineari.
        var origine = new string('x', 200_000);
        var testo = Ostile(64_000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var check = TextRules.Check(origine, testo);
        sw.Stop();
        Assert.Contains("html_mismatch", check.Errors);
        Assert.True(sw.ElapsedMilliseconds < 200, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Una_traduzione_oltre_il_limite_non_passa_e_al_limite_si()
    {
        var limite = TextRules.MaxLength("Ciao");
        Assert.Equal(1000, limite);
        Assert.Contains("too_long", TextRules.Check("Ciao", new string('a', limite + 1)).Errors);
        Assert.True(TextRules.Check("Ciao", new string('a', limite)).Ok);
        Assert.Equal(5000 + 0, TextRules.MaxLength(new string('x', 1000)));
    }

    [Theory]
    [InlineData("a<b>", "forbidden_chars")]
    [InlineData("{{nome}}", "forbidden_chars")]
    [InlineData("[ESEMPIO]\nuno", "forbidden_chars")]
    [InlineData(" [ESEMPIO] uno", "surrounding_whitespace")]
    [InlineData("", "empty")]
    public void Una_parola_non_ha_tag_segnaposto_o_a_capo(string testo, string errore) =>
        Assert.Contains(errore, TextRules.CheckWord("pane", testo).Errors);

    [Fact]
    public void Una_parola_e_breve_e_il_resto_sono_avvisi()
    {
        Assert.True(TextRules.CheckWord("pane", new string('a', TextRules.MaxWordLength)).Ok);
        Assert.Contains("too_long", TextRules.CheckWord("pane", new string('a', TextRules.MaxWordLength + 1)).Errors);
        var check = TextRules.CheckWord("pane", "[ESEMPIO] uno / due tre quattro 5");
        Assert.True(check.Ok);
        Assert.Equal(["digits", "several_forms", "many_words"], check.Warnings);
        Assert.Equal(["same_as_source"], TextRules.CheckWord("pane", "Pane").Warnings);
    }

    [Fact]
    public void I_quasi_doppioni_hanno_la_stessa_chiave()
    {
        Assert.Equal(TextRules.NearKey("[ESEMPIO] l'abba"), TextRules.NearKey("[Esempio] L’àbba"));
        Assert.NotEqual(TextRules.NearKey("[ESEMPIO] abba"), TextRules.NearKey("[ESEMPIO] aba"));
    }
}
