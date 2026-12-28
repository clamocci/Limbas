// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Limbas.Application;

public record TextCheck(string Normalized, List<string> Errors, List<string> Warnings)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Controllo del testo di una traduzione (piano §4), lo stesso sul server e, in futuro, anticipato nella pagina.
/// Il testo finisce dentro un'app: per questo i segnaposto e i tag devono restare quelli dell'italiano.
/// </summary>
public static partial class TextRules
{
    // Ogni espressione che lavora su un testo scritto da un utente ha un tempo massimo: oltre, il testo non si accetta.
    // (La lunghezza si controlla comunque prima di ogni espressione, e queste sono scritte perché il tempo cresca in modo lineare.)
    private const int RegexTimeoutMs = 250;

    // Segnaposto: si confrontano nella forma esatta scritta nell'italiano, perché l'app li riconosce solo così.
    [GeneratedRegex(@"\{\{[^{}]*\}\}", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex Placeholder();

    // Tag con gli attributi, tenendo conto delle virgolette (un ">" dentro un attributo non chiude il tag).
    // Né il nome del tag né quello di un attributo possono contenere «<»: così un «<» comincia sempre un altro tag e le prove
    // di una riga non si sovrappongono (con «<a b<a b<a …» il tempo cresceva col quadrato della lunghezza).
    [GeneratedRegex("""<\/?[A-Za-z][^\s/><]*(?:\s+[^\s=<>/]+(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'<>]+))?)*\s*\/?>""", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex Tag();

    // Un "<" che comincia qualcosa che sembra un tag ma non lo è (non chiuso, commento, ecc.).
    [GeneratedRegex(@"<[A-Za-z/!?][^\s<]*", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex StrayAngle();

    [GeneratedRegex(@"\s+", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^<\/?([A-Za-z][^\s/><]*)", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex TagName();

    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
        { "br", "hr", "img", "input", "wbr", "meta", "link" };

    public static string Normalize(string s) => s.Normalize(NormalizationForm.FormC);

    /// <summary>
    /// Caratteri che non si vedono o che cambiano il verso di lettura (larghezza zero, comandi bidirezionali, separatori di riga):
    /// due testi che sembrano uguali non lo sarebbero. `allowedFrom` elenca quelli ammessi (per esempio quelli già nell'italiano).
    /// </summary>
    public static bool HasHidden(string text, string allowedFrom = "")
    {
        foreach (var rune in text.EnumerateRunes())
            if ((Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format || IsBlank(rune.Value)) && !allowedFrom.Contains(rune.ToString(), StringComparison.Ordinal))
                return true;
        return false;
    }

    // Separatori di riga e caratteri di altre categorie che si vedono come vuoti (i selettori di variante restano ammessi).
    private static bool IsBlank(int c) => c is 0x2028 or 0x2029 or 0x034F or 0x115F or 0x1160 or 0x2800 or 0x3164 or 0xFFA0;

    /// <summary>Nei testi liberi (note, motivi) si ammette il congiuntore degli emoji composti.</summary>
    public const string EmojiJoiner = "\u200D";

    public static TextCheck Check(string source, string translation)
    {
        var src = Normalize(source);
        var text = Normalize(translation);
        var errors = new List<string>();
        var warnings = new List<string>();

        // Prima di ogni espressione regolare: un testo oltre il limite non si legge nemmeno.
        if (text.Length > MaxLength(src)) return new TextCheck(text, ["too_long"], warnings);
        try { CheckBody(src, text, errors, warnings); }
        catch (RegexMatchTimeoutException) { errors.Add("html_mismatch"); }
        return new TextCheck(text, errors.Distinct().ToList(), warnings);
    }

    private static void CheckBody(string src, string text, List<string> errors, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(text)) errors.Add("empty");
        else if (Edges(text) != Edges(src)) errors.Add("surrounding_whitespace");   // spazi ai lati uguali all'italiano

        // Segnaposto: stessi, nello stesso numero, ordine libero; nessuna graffa in più o in meno.
        var restoSrc = Placeholder().Replace(src, "");
        var restoTxt = Placeholder().Replace(text, "");
        if (!SameMultiset(Placeholder().Matches(src).Select(m => m.Value), Placeholder().Matches(text).Select(m => m.Value))
            || Braces(restoSrc) != Braces(restoTxt))
            errors.Add("placeholders_mismatch");

        if (HasHidden(text, src)) errors.Add("forbidden_chars");

        // HTML: stessi tag con gli stessi attributi, ben annidati, e nessun "<" sospetto in più.
        var tagsSrc = Tags(src);
        var tagsTxt = Tags(text);
        var htmlOk = SameMultiset(tagsSrc, tagsTxt)
            && SameMultiset(Stray(Tag().Replace(src, "")), Stray(Tag().Replace(text, "")))
            && (!Balanced(tagsSrc) || Balanced(tagsTxt));
        if (!htmlOk) errors.Add("html_mismatch");

        if (text.Length > src.Length * 2 + 20) warnings.Add("much_longer_than_source");
    }

    /// <summary>Una forma dell'archivio è una parola (o una locuzione breve), non una frase dell'app.</summary>
    public const int MaxWordLength = 80;

    private const int ManyWords = 4;

    /// <summary>
    /// Controllo delle parole dell'archivio. Gli errori fermano; gli avvisi sono per il curatore, che decide.
    /// La forma uguale all'italiano è ammessa.
    /// </summary>
    public static TextCheck CheckWord(string source, string translation)
    {
        var text = Normalize(translation);
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(text)) errors.Add("empty");
        else if (text != text.Trim()) errors.Add("surrounding_whitespace");
        if (text.Length > MaxWordLength) errors.Add("too_long");
        // Segnaposto, tag e a capo non esistono in una parola.
        if (text.Any(c => c is '<' or '>' or '{' or '}' || char.IsControl(c)) || HasHidden(text)) errors.Add("forbidden_chars");

        if (text.Any(char.IsDigit)) warnings.Add("digits");
        if (text.IndexOfAny(['/', ',', ';']) >= 0) warnings.Add("several_forms");
        if (Spaces().Split(text.Trim()).Length > ManyWords) warnings.Add("many_words");
        if (string.Equals(text, Normalize(source), StringComparison.OrdinalIgnoreCase)) warnings.Add("same_as_source");

        return new TextCheck(text, errors, warnings);
    }

    /// <summary>Un proverbio, un modo di dire o una frase di tutti i giorni.</summary>
    public const int MaxPhraseLength = 300;

    public static TextCheck CheckPhrase(string source, string translation)
    {
        var text = Normalize(translation);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) errors.Add("empty");
        else if (text != text.Trim()) errors.Add("surrounding_whitespace");
        if (text.Length > MaxPhraseLength) errors.Add("too_long");
        if (text.Any(c => c is '<' or '>' or '{' or '}' || char.IsControl(c)) || HasHidden(text)) errors.Add("forbidden_chars");
        return new TextCheck(text, errors, []);
    }

    /// <summary>Il controllo giusto per il progetto: parole (con varianti) o frasi di un'app.</summary>
    public static TextCheck For(bool word, string source, string translation) => word ? CheckWord(source, translation) : Check(source, translation);

    /// <summary>Come sopra, ma proverbi e frasi di tutti i giorni (progetti «proverbi» e «frasi») hanno la loro misura.</summary>
    public static TextCheck For(string project, bool word, string source, string translation) =>
        project is "proverbi" or "frasi" ? CheckPhrase(source, translation)
        : project == "locali" ? CheckWord("", translation)       // la forma è anche il titolo: «uguale all'italiano» non ha senso
        : For(word, source, translation);

    /// <summary>Due grafie con la stessa chiave differiscono solo per maiuscole, accenti, apostrofi, trattini o spazi: quasi doppioni.</summary>
    public static string NearKey(string text)
    {
        var key = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
        return key.ToString();
    }

    /// <summary>Oltre questo una traduzione non è credibile: si rifiuta (e la pagina non la lascia scrivere).</summary>
    public static int MaxLength(string source) => Math.Max(1000, source.Length * 5);

    private static string Edges(string s)
    {
        var t = s.Trim();
        return t.Length == 0 ? "" : s[..(s.Length - s.TrimStart().Length)] + "|" + s[(s.TrimEnd().Length)..];
    }

    private static string Braces(string s) => $"{s.Count(c => c == '{')}/{s.Count(c => c == '}')}";

    private static List<string> Tags(string s) =>
        Tag().Matches(s).Select(m => Spaces().Replace(m.Value, " ").Replace(" >", ">").Replace(" />", "/>")).ToList();

    private static IEnumerable<string> Stray(string s) => StrayAngle().Matches(s).Select(m => m.Value);

    private static bool Balanced(List<string> tags)
    {
        var stack = new Stack<string>();
        foreach (var t in tags)
        {
            var name = TagName().Match(t).Groups[1].Value.ToLowerInvariant();
            if (t.EndsWith("/>") || Void.Contains(name)) continue;
            if (t.StartsWith("</")) { if (stack.Count == 0 || stack.Pop() != name) return false; }
            else stack.Push(name);
        }
        return stack.Count == 0;
    }

    private static bool SameMultiset(IEnumerable<string> a, IEnumerable<string> b) =>
        a.Order(StringComparer.Ordinal).SequenceEqual(b.Order(StringComparer.Ordinal));
}
