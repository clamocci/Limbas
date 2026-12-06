// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;

namespace Limbas.Tests;

public class TextRulesTests
{
    [Theory]
    [InlineData("Ciao {{name}}", "[ESEMPIO] Ciao {{name}}")]
    [InlineData("{{from}} ti ha scritto: {{text}}", "[ESEMPIO] {{text}} da {{from}}")]                  // ordine libero
    [InlineData("Ciao {{ name }}", "[ESEMPIO] {{name}}")]                                              // spazi dentro le graffe
    [InlineData("Leggi le <b>novità</b>", "[ESEMPIO] <b>novità</b> qui")]
    [InlineData("A<br>B", "[ESEMPIO] A<br>B")]
    [InlineData("<a href=\"/x\">Vai</a>", "[ESEMPIO] <a  href=\"/x\">Vai</a>")]                         // spazi nel tag
    public void Testi_validi_passano(string it, string tr) => Assert.True(TextRules.Check(it, tr).Ok);

    [Theory]
    [InlineData("Ciao", "")]
    [InlineData("Ciao", "   ")]
    public void Il_testo_vuoto_non_passa(string it, string tr) => Assert.Contains("empty", TextRules.Check(it, tr).Errors);

    [Theory]
    [InlineData(" ESEMPIO")]
    [InlineData("ESEMPIO ")]
    [InlineData("ESEMPIO\n")]
    public void Gli_spazi_ai_lati_non_passano(string tr) =>
        Assert.Contains("surrounding_whitespace", TextRules.Check("Ciao", tr).Errors);

    [Theory]
    [InlineData("Ciao {{name}}", "ESEMPIO")]                              // manca
    [InlineData("Ciao {{name}}", "ESEMPIO {{name}} {{name}}")]            // in più (numero diverso)
    [InlineData("Ciao {{name}}", "ESEMPIO {{nome}}")]                     // nome diverso
    [InlineData("Ciao", "ESEMPIO {{name}}")]                              // non c'era
    [InlineData("{{a}} {{b}}", "ESEMPIO {{a}} {{a}}")]                    // stessi nomi ma numero sbagliato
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
}
