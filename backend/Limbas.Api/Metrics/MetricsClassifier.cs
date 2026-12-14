// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.RegularExpressions;
using Limbas.Api.Endpoints;

namespace Limbas.Api.Metrics;

/// <summary>Le regole pure delle statistiche: da ciò che arriva a un valore di un elenco chiuso. Niente di ciò che arriva si salva com'è.</summary>
public static partial class MetricsClassifier
{
    public const string Other = "altro";
    public const int TermMin = 2;
    public const int TermMax = 60;
    public const int TermMaxWords = 6;

    /// <summary>Le lingue, nell'ordine in cui si elencano.</summary>
    public static readonly string[] Languages = ["sdc", "src", "sro", "sdn", "nuorese", "algherese", "tabarchino"];
    public static readonly string[] Pages =
    [
        "home", "parole", "parola", "parole-aggiungi", "frasi", "frase", "modo", "frasi-aggiungi", "atlante", "archivio", "cultura", "cultura-sezione",
        "cultura-pezzo", "cultura-autore", "cultura-aggiungi", "contribuisci", "traduci", "revisione", "chi-siamo", "contatti", "dati-aperti", "entra",
        "profilo", "privacy", "invito", "regole", "404", Other,
    ];
    public static readonly string[] Forms = ["traduci", "frase", "parola", "modo", "poesia", "filastrocca", "indovinello", "voce", "corso", "registrazione", "contatti"];
    public static readonly string[] Categories = ["nome", "verbo", "aggettivo", "avverbio", Other];
    public static readonly string[] BrowserLanguages = ["it", "en", "de", "fr", "es", "pt", "ca"];

    private static readonly string[] Robots = ["bot", "crawl", "spider", "slurp", "headless", "lighthouse", "curl", "wget", "python"];

    public static bool IsRobot(string? userAgent) =>
        string.IsNullOrWhiteSpace(userAgent) || Robots.Any(r => userAgent.Contains(r, StringComparison.OrdinalIgnoreCase));

    public static string Device(string userAgent)
    {
        bool Has(string s) => userAgent.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("iPad") || Has("Tablet") || (Has("Android") && !Has("Mobi"))) return "tablet";
        return Has("Mobi") || Has("iPhone") ? "telefono" : "computer";
    }

    /// <summary>La prima lingua di `Accept-Language`, due lettere.</summary>
    public static string BrowserLanguage(string? acceptLanguage)
    {
        var first = (acceptLanguage ?? "").Split(',')[0].Split(';')[0].Trim().Split('-')[0].ToLowerInvariant();
        return BrowserLanguages.Contains(first) ? first : Other;
    }

    /// <summary>Da un nome host alla categoria della provenienza; null = dalla stessa origine, che non è una provenienza.</summary>
    public static string? Source(string? host)
    {
        var h = (host ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        if (h.Length == 0) return "diretto";
        if (h == "interno") return null;
        var labels = h.Split('.');
        // Il nome del sito: l'etichetta prima del suffisso («www.google.co.uk» → google).
        bool Named(params string[] names) => labels.SkipLast(1).Any(names.Contains);
        bool Domain(params string[] domains) => domains.Any(d => h == d || h.EndsWith("." + d, StringComparison.Ordinal));
        if (Domain("macondoapp.eu")) return "macondo";
        if (Domain("wikipedia.org")) return "wikipedia";
        if (h.EndsWith(".edu.it", StringComparison.Ordinal) || Domain("istruzione.it", "edu.it")) return "scuola";
        if (Domain("t.co", "x.com", "youtu.be", "bsky.app", "threads.net") || Named("facebook", "instagram", "twitter", "threads", "linkedin", "reddit", "tiktok", "youtube"))
            return "social";
        if (Domain("search.brave.com") || Named("google", "bing", "duckduckgo", "ecosia", "qwant", "yahoo", "startpage")) return "ricerca";
        return Other;
    }

    [GeneratedRegex("^[a-z0-9-]{1,30}$")]
    private static partial Regex CampaignShape();

    public static bool IsCampaign(string? value) => value is not null && CampaignShape().IsMatch(value);

    [GeneratedRegex(@"@|http|www\.")]
    private static partial Regex Address();

    /// <summary>Il codice fiscale, anche con le lettere al posto delle cifre (omocodia); si cerca nel testo senza separatori.</summary>
    [GeneratedRegex("[a-z]{6}[0-9lmnp-v]{2}[abcdehlmprst][0-9lmnp-v]{2}[a-z][0-9lmnp-v]{3}[a-z]")]
    private static partial Regex TaxCode();

    /// <summary>Con cinque cifre in tutto, comunque separate, può essere un telefono, un documento, un conto.</summary>
    private const int MaxDigits = 4;

    private static bool LooksPersonal(string term) =>
        Address().IsMatch(term) || term.Count(char.IsDigit) > MaxDigits || TaxCode().IsMatch(string.Concat(term.Where(char.IsLetterOrDigit)));

    /// <summary>
    /// Il testo cercato com'è lecito salvarlo (minuscolo, senza accenti, uno spazio fra le parole), o null se potrebbe essere di una persona:
    /// un indirizzo, un link, un numero lungo, un codice fiscale, una frase intera.
    /// </summary>
    public static string? CleanTerm(string? text)
    {
        var words = PublicEndpoints.Fold(text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var term = new string(string.Join(' ', words).Where(c => !char.IsControl(c)).ToArray());
        return term.Length is < TermMin or > TermMax || words.Length > TermMaxWords || LooksPersonal(term) ? null : term;
    }
}
