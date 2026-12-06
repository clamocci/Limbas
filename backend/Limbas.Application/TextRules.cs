// SPDX-License-Identifier: AGPL-3.0-or-later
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
    [GeneratedRegex(@"\{\{\s*([^{}]*?)\s*\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"<\/?[A-Za-z][^<>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"<[A-Za-z/!?]")]
    private static partial Regex StrayAngle();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static string Normalize(string s) => s.Normalize(NormalizationForm.FormC);

    public static TextCheck Check(string source, string translation)
    {
        var text = Normalize(translation);
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(text)) errors.Add("empty");
        else if (text != text.Trim()) errors.Add("surrounding_whitespace");

        if (!SameMultiset(Names(source), Names(text))) errors.Add("placeholders_mismatch");

        var tagsSource = Tags(Normalize(source));
        var tagsText = Tags(text);
        if (!SameMultiset(tagsSource, tagsText)) errors.Add("html_mismatch");
        // Un "<" che sembra l'inizio di un tag ma non lo è (es. "<script" senza ">") non deve passare.
        if (StrayAngle().IsMatch(Tag().Replace(text, "")) && !StrayAngle().IsMatch(Tag().Replace(Normalize(source), "")))
            errors.Add("html_mismatch");

        if (text.Length > source.Length * 2 + 20) warnings.Add("much_longer_than_source");

        return new TextCheck(text, errors.Distinct().ToList(), warnings);
    }

    private static List<string> Names(string s) =>
        Placeholder().Matches(s).Select(m => m.Groups[1].Value).ToList();

    private static List<string> Tags(string s) =>
        Tag().Matches(s).Select(m => Spaces().Replace(m.Value, " ").Replace(" >", ">").Replace(" />", "/>")).ToList();

    private static bool SameMultiset(List<string> a, List<string> b) =>
        a.Count == b.Count && a.Order(StringComparer.Ordinal).SequenceEqual(b.Order(StringComparer.Ordinal));
}
