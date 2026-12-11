// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Limbas.Domain;

/// <summary>
/// Le chiavi di confronto di «Cultura»: minuscole, senza accenti, con gli spazi ridotti a uno e un solo tipo di apostrofo.
/// È l'unica funzione che le calcola (chi inserisce un autore o un elemento passa da qui, mai a mano): l'indice unico degli autori,
/// la ricerca e il riconoscimento degli omonimi si fidano che sia sempre la stessa.
/// </summary>
public static class CultureKeys
{
    /// <summary>Il testo senza maiuscole né accenti («Sennòre» → «sennore»), spazi ridotti a uno, tolti ai lati.</summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(c is '’' or '‘' or 'ʼ' or '`' or '´' ? '\'' : c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    /// <summary>La chiave del nome di un autore.</summary>
    public static string Name(string name) => Fold(name);

    /// <summary>La chiave del paese di un autore.</summary>
    public static string Place(string place) => Fold(place);

    /// <summary>Il testo da cercare di un elemento: titolo, versi e traduzioni, uno per riga.</summary>
    public static string Search(string title, IEnumerable<string> texts) =>
        string.Join('\n', new[] { title }.Concat(texts).Select(Fold).Where(t => t.Length > 0));
}
