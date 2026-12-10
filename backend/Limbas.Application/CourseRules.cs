// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;

namespace Limbas.Application;

/// <summary>Una scheda compilata, controllata: le forme piene (già normalizzate), gli errori e gli avvisi per campo, il riassunto.</summary>
public record CourseFormsCheck(Dictionary<string, string> Forms, Dictionary<string, List<string>> Errors, Dictionary<string, List<string>> Warnings, string Summary)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Le regole di una scheda con campi (nomi, aggettivi, verbi). Ogni forma passa dalle regole di testo delle parole; il resto della proposta
/// è il riassunto, che si legge ovunque come il testo di una proposta qualunque.
/// </summary>
public static class CourseRules
{
    /// <summary>Errore che non riguarda un campo solo (nessuna casella piena).</summary>
    public const string WholeCard = "_";
    public const string Separator = " · ";

    public static bool HasFields(string kind) => kind is CourseProject.Noun or CourseProject.Adjective or CourseProject.Verb;

    /// <summary>
    /// `fieldKeys` sono i campi della scheda nell'ordine; per i verbi si accetta anche `inf`, il verbo usato, che è obbligatorio.
    /// Le caselle vuote sono ammesse, ma almeno una deve essere piena (oltre a `inf`).
    /// </summary>
    public static CourseFormsCheck Check(string kind, string unitText, IReadOnlyList<string> fieldKeys, IReadOnlyDictionary<string, string?>? input)
    {
        var forms = new Dictionary<string, string>(StringComparer.Ordinal);
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var warnings = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var verb = kind == CourseProject.Verb;
        var allowed = verb ? fieldKeys.Append(CourseProject.Infinitive).ToHashSet() : fieldKeys.ToHashSet();

        foreach (var (key, raw) in input ?? new Dictionary<string, string?>())
        {
            if (!allowed.Contains(key)) { errors[key] = ["unknown_field"]; continue; }
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var check = TextRules.CheckWord(unitText, raw);
            if (!check.Ok) errors[key] = check.Errors;
            else
            {
                forms[key] = check.Normalized;
                if (check.Warnings.Count > 0) warnings[key] = check.Warnings;
            }
        }
        if (verb && !forms.ContainsKey(CourseProject.Infinitive) && !errors.ContainsKey(CourseProject.Infinitive))
            errors[CourseProject.Infinitive] = ["empty"];
        if (!forms.Keys.Any(k => k != CourseProject.Infinitive) && !errors.Keys.Any(k => k != CourseProject.Infinitive))
            errors[WholeCard] = ["empty"];

        return new CourseFormsCheck(forms, errors, warnings, errors.Count == 0 ? Summarize(kind, fieldKeys, forms) : "");
    }

    /// <summary>Forme piene nell'ordine dei campi, unite da « · »; per i verbi l'infinito davanti, poi «: ».</summary>
    public static string Summarize(string kind, IReadOnlyList<string> fieldKeys, IReadOnlyDictionary<string, string> forms)
    {
        var body = string.Join(Separator, fieldKeys.Where(forms.ContainsKey).Select(k => forms[k]));
        return kind == CourseProject.Verb && forms.TryGetValue(CourseProject.Infinitive, out var inf) ? $"{inf}: {body}" : body;
    }

    /// <summary>Completa = tutti i campi sono pieni.</summary>
    public static bool IsComplete(IReadOnlyList<string> fieldKeys, IEnumerable<string> filledKeys)
    {
        var filled = filledKeys.ToHashSet();
        return fieldKeys.All(filled.Contains);
    }

    /// <summary>Le stesse forme (chiavi e testi)?</summary>
    public static bool Same(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out var t) && t == x.Value);
}
