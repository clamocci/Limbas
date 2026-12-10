// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Una scheda con i suoi campi, in ordine.</summary>
internal sealed record CardInfo(CourseCard Card, IReadOnlyList<CourseField> Fields)
{
    public IReadOnlyList<string> Keys { get; } = Fields.Select(f => f.Key).ToList();
    public bool HasFields => CourseRules.HasFields(Card.Kind);
}

/// <summary>Letture comuni alle pagine dei corsi: schede, forme delle proposte e le loro forme in risposta.</summary>
internal static class CourseView
{
    public static async Task<Dictionary<Guid, CardInfo>> ByUnitsAsync(LimbasDb db, IEnumerable<Guid> unitIds, CancellationToken ct)
    {
        var ids = unitIds.Distinct().ToList();
        var cards = await db.CourseCards.AsNoTracking().Where(c => ids.Contains(c.UnitId)).ToListAsync(ct);
        var cardIds = cards.Select(c => c.Id).ToList();
        var fields = (await db.CourseFields.AsNoTracking().Where(f => cardIds.Contains(f.CardId)).OrderBy(f => f.Position).ToListAsync(ct)).ToLookup(f => f.CardId);
        return cards.ToDictionary(c => c.UnitId, c => new CardInfo(c, fields[c.Id].ToList()));
    }

    public static async Task<CardInfo?> ByUnitAsync(LimbasDb db, Guid unitId, CancellationToken ct) =>
        (await ByUnitsAsync(db, [unitId], ct)).GetValueOrDefault(unitId);

    public static async Task<Dictionary<Guid, List<ProposalForm>>> FormsAsync(LimbasDb db, IEnumerable<Guid> proposalIds, CancellationToken ct)
    {
        var ids = proposalIds.Distinct().ToList();
        return (await db.ProposalForms.AsNoTracking().Where(f => ids.Contains(f.ProposalId)).ToListAsync(ct))
            .GroupBy(f => f.ProposalId).ToDictionary(g => g.Key, g => g.ToList());
    }

    public static Dictionary<string, string?> AsInput(IEnumerable<ProposalForm>? forms) =>
        (forms ?? []).ToDictionary(f => f.Key, f => (string?)f.Text);

    /// <summary>Le forme di una proposta nell'ordine della scheda: il verbo usato davanti, poi i campi pieni. Vuoto se la scheda non ha campi.</summary>
    public static IReadOnlyList<object> FormsDto(CardInfo? card, IEnumerable<ProposalForm>? forms)
    {
        if (card is null || !card.HasFields || forms is null) return [];
        var byKey = forms.ToDictionary(f => f.Key, f => f.Text);
        var result = new List<object>();
        if (byKey.TryGetValue(CourseProject.Infinitive, out var inf)) result.Add(new { key = CourseProject.Infinitive, label = "infinito", text = inf });
        foreach (var f in card.Fields)
            if (byKey.TryGetValue(f.Key, out var text)) result.Add(new { key = f.Key, label = f.Label, text });
        return result;
    }

    public static object CardDto(CardInfo c) => CardDto(c, null, []);

    /// <summary>`Base` è il verbo della lingua (la scelta, altrimenti la prima approvata); `Known` le forme già nell'archivio per la parola.</summary>
    public static object CardDto(CardInfo c, string? @base, IReadOnlyList<object> known) => new
    {
        unitId = c.Card.UnitId, wordUnitId = c.Card.WordUnitId, kind = c.Card.Kind, theme = c.Card.Theme, lesson = c.Card.Lesson,
        tense = c.Card.Tense, situation = c.Card.Situation,
        fields = c.Fields.Select(f => new { key = f.Key, label = f.Label, hint = f.Hint, example = f.Example }).ToList(),
        @base, known,
    };

    /// <summary>
    /// Le forme approvate di una parola dell'archivio in una lingua, la scelta del corso per prima (se c'è e vale ancora),
    /// poi le altre nell'ordine in cui sono state approvate.
    /// </summary>
    public static async Task<List<(Guid Id, string Text, string? Place, bool Chosen)>> WordFormsAsync(LimbasDb db, Guid unitId, string language, CancellationToken ct)
    {
        var chosen = await db.CourseChoices.AsNoTracking().Where(c => c.UnitId == unitId && c.LanguageCode == language).Select(c => (Guid?)c.ProposalId).SingleOrDefaultAsync(ct);
        var rows = await db.Proposals.AsNoTracking().Where(p => p.UnitId == unitId && p.LanguageCode == language && p.Status == ProposalStatus.Approved)
            .OrderBy(p => p.DecidedAt).ThenBy(p => p.Text).Select(p => new { p.Id, p.Text, p.Place }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.Text, r.Place, r.Id == chosen)).OrderByDescending(r => r.Item4).ToList();
    }

    /// <summary>Il verbo della lingua per una scheda: la scelta, altrimenti la prima approvata, altrimenti niente.</summary>
    public static async Task<string?> BaseVerbAsync(LimbasDb db, CourseCard card, string language, CancellationToken ct) =>
        card.Kind != CourseProject.Verb || card.WordUnitId is not { } word ? null
            : (await WordFormsAsync(db, word, language, ct)).Select(f => f.Text).FirstOrDefault();

    /// <summary>Il controllo del testo giusto per l'unità: una frase di un corso vale come una frase di tutti i giorni, le altre come parole.</summary>
    public static TextCheck CheckText(string slug, string? cardKind, bool variants, string source, string text) =>
        slug == CourseProject.Slug ? (cardKind == CourseProject.Phrase ? TextRules.CheckPhrase(source, text) : TextRules.CheckWord(source, text))
            : TextRules.For(slug, variants, source, text);

    public static async Task<string?> KindOfUnitAsync(LimbasDb db, Guid unitId, CancellationToken ct) =>
        await db.CourseCards.AsNoTracking().Where(c => c.UnitId == unitId).Select(c => c.Kind).SingleOrDefaultAsync(ct);

    /// <summary>Gli errori di una scheda compilata come elenco piatto di codici (per le righe della revisione).</summary>
    public static IReadOnlyList<string> Flat(Dictionary<string, List<string>> byField) => byField.Values.SelectMany(x => x).Distinct().ToList();
}
