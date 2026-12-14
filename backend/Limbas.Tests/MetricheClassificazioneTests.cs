// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Metrics;

namespace Limbas.Tests;

/// <summary>Le regole pure delle statistiche: da ciò che arriva a un valore di un elenco chiuso.</summary>
public class MetricheClassificazioneTests
{
    [Theory]
    [InlineData("", "diretto")]
    [InlineData("interno", null)]
    [InlineData("www.google.co.uk", "ricerca")]
    [InlineData("duckduckgo.com", "ricerca")]
    [InlineData("l.facebook.com", "social")]
    [InlineData("t.co", "social")]
    [InlineData("it.wikipedia.org", "wikipedia")]
    [InlineData("macondoapp.eu", "macondo")]
    [InlineData("liceo.edu.it", "scuola")]
    [InlineData("esempio.it", "altro")]
    [InlineData("google.esempio.it.evil.example", "ricerca")]
    public void LaProvenienzaEUnaCategoria(string host, string? expected) => Assert.Equal(expected, MetricsClassifier.Source(host));

    [Theory]
    [InlineData("  Gatto   Nero ", "gatto nero")]
    [InlineData("Perché", "perche")]
    [InlineData("nome@esempio.it", null)]
    [InlineData("https://esempio.it", null)]
    [InlineData("www.esempio.it", null)]
    [InlineData("telefono 34712345", null)]
    [InlineData("347 123 45 67", null)]
    [InlineData("347-12.3", null)]
    [InlineData("chiama 3 4 7 1 2", null)]
    [InlineData("RSSMRA85M01H501Z", null)]
    [InlineData("rss mra 85m01 h501z", null)]
    [InlineData("rssmraurmlmhrlmz", null)]
    [InlineData("anno 1984", "anno 1984")]
    [InlineData("a", null)]
    [InlineData("una frase intera di troppe parole da tenere", null)]
    public void UnTestoCheSembraPersonaleNonSiTiene(string text, string? expected) => Assert.Equal(expected, MetricsClassifier.CleanTerm(text));

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Mobile/15E148", "telefono")]
    [InlineData("Mozilla/5.0 (iPad; CPU OS 18_0 like Mac OS X)", "tablet")]
    [InlineData("Mozilla/5.0 (Linux; Android 15; SM-X700)", "tablet")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64)", "computer")]
    public void IlDispositivo(string agent, string expected) => Assert.Equal(expected, MetricsClassifier.Device(agent));

    [Theory]
    [InlineData(null, true)]
    [InlineData("Googlebot/2.1", true)]
    [InlineData("curl/8.0", true)]
    [InlineData("Mozilla/5.0 HeadlessChrome/130", true)]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64) Firefox/140.0", false)]
    public void IRobotNonSiContano(string? agent, bool expected) => Assert.Equal(expected, MetricsClassifier.IsRobot(agent));

    [Theory]
    [InlineData("it-IT,it;q=0.9", "it")]
    [InlineData("sc-IT", "altro")]
    [InlineData("", "altro")]
    public void LaLinguaDelBrowser(string header, string expected) => Assert.Equal(expected, MetricsClassifier.BrowserLanguage(header));
}
