// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;

namespace Limbas.Api.Endpoints;

public record VerseIn(string? Text, string? Translation);
public record RiddleIn(string? Question, string? Translation, string? Answer, string? AnswerTranslation);
public record NewAuthorIn(string? Name, string? Place, int? Born, bool? BornApprox, int? Died, string? Bio, string? BioBy, bool? ShowBio);
public record OriginIn(string? Kind, string? Note);

/// <summary>Il corpo di un inserimento (e di una modifica): la forma definitiva sta in `docs/Da fare/2026-12-10-cultura/contratto-sezioni.md`.</summary>
public record ContributionRequest(string? Kind, string? Title, string? Language, string? Place, string? When, List<string>? Topics,
    List<VerseIn>? Verses, List<RiddleIn>? Riddles, Guid? AuthorId, NewAuthorIn? NewAuthor, string? Relation, string? RelationWord, OriginIn? Origin, bool? Consent, string? Note = null);

/// <summary>Il nuovo autore, già controllato e pulito.</summary>
public sealed record AuthorSpec(string Name, string Place, int Born, bool BornApprox, int? Died, string? Bio, string? BioBy, bool ShowBio);

/// <summary>Il contributo controllato: testi puliti, tutto nei limiti. Non ha ancora toccato il database.</summary>
public sealed record ContributionForm(string Kind, string Title, string Language, string? Place, string? When, IReadOnlyList<string> Topics,
    IReadOnlyList<(string Text, string Translation)> Verses, IReadOnlyList<(string Question, string Translation, string Answer, string AnswerTranslation)> Riddles,
    Guid? AuthorId, AuthorSpec? NewAuthor, string? Relation, string? RelationWord, string OriginKind, string? OriginNote, bool Consent, string? Note);

/// <summary>
/// Il controllo di forma dei contributi, uguale per l'inserimento, la modifica e le correzioni del curatore. Tutti i testi sono normalizzati (NFC),
/// senza spazi doppi, e niente `<`, `>` o caratteri di controllo; i nomi e i titoli rifiutano anche `{ } & "` come i soprannomi.
/// </summary>
public static class CultureContributionForm
{
    public const int TitleMin = 2, TitleMax = 120, PlaceMax = 120, WhenMax = 80;
    public const int VersesMax = 80, RiddlesMax = 12, LineMax = 300, QuestionMax = 300, AnswerMax = 120;
    public const int BioMax = 400, BioByMax = 120, NameMax = 120, BornMin = 1000;

    public static readonly string[] Kinds = [CultureKinds.Poem, CultureKinds.Rhyme, CultureKinds.Song, CultureKinds.Lullaby, CultureKinds.Riddles];

    private static readonly char[] StrictChars = ['<', '>', '{', '}', '&', '"'];

    /// <summary>Un testo su una riga, pulito; null se manca o non rispetta i limiti. `strict` toglie anche `{ } & "`.</summary>
    public static string? Line(string? value, int min, int max, bool strict)
    {
        if (value is null) return null;
        var text = string.Join(' ', value.Normalize(System.Text.NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length < min || text.Length > max || text.Any(char.IsControl) || TextRules.HasHidden(text) || text.IndexOfAny(['<', '>']) >= 0) return null;
        return strict && text.IndexOfAny(StrictChars) >= 0 ? null : text;
    }

    /// <summary>Un testo su più righe (le «Note»): righe pulite, al massimo una riga vuota di seguito; null se è vuoto o non va (`errors`).</summary>
    public static string? Paragraphs(string? value, int max, List<string> errors, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var lines = value.Normalize(System.Text.NormalizationForm.FormC).ReplaceLineEndings("\n").Split('\n')
            .Select(l => string.Join(' ', l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        var text = System.Text.RegularExpressions.Regex.Replace(string.Join('\n', lines), "\n{3,}", "\n\n").Trim('\n');
        if (text.Length == 0) return null;
        if (text.Length > max || text.Any(c => char.IsControl(c) && c != '\n') || TextRules.HasHidden(text, TextRules.EmojiJoiner) || text.IndexOfAny(['<', '>']) >= 0) { errors.Add(field); return null; }
        return text;
    }

    private static string? Optional(string? value, int max, bool strict, List<string> errors, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = Line(value, 1, max, strict);
        if (text is null) errors.Add(field);
        return text;
    }

    /// <summary>I campi del nuovo autore (stesse regole all'inserimento e quando il curatore lo corregge). `errors` riceve i nomi dei campi sbagliati.</summary>
    public static AuthorSpec? Author(NewAuthorIn a, int year, List<string> errors)
    {
        var before = errors.Count;
        var name = Line(a.Name, 2, NameMax, true);
        var place = Line(a.Place, 1, PlaceMax, true);
        if (name is null) errors.Add("newAuthor.name");
        if (place is null) errors.Add("newAuthor.place");
        if (a.Born is not { } born || born < BornMin || born > year) { errors.Add("born"); born = 0; }
        if (a.Died is { } died && (died < born || died > year)) errors.Add("died");
        var bio = Optional(a.Bio, BioMax, false, errors, "bio");
        var by = Optional(a.BioBy, BioByMax, true, errors, "bioBy");
        if (errors.Count > before) return null;
        return new AuthorSpec(name!, place!, born, a.BornApprox ?? false, a.Died, bio, by, a.ShowBio ?? a.Died is not null);
    }

    /// <summary>Controlla la richiesta. Con errori: l'elenco dei campi sbagliati. Il consenso non si guarda qui (ha il suo errore).</summary>
    public static (ContributionForm? Form, List<string> Errors) Check(ContributionRequest req, int year)
    {
        var errors = new List<string>();
        var kind = req.Kind ?? "";
        if (!Kinds.Contains(kind)) { errors.Add("kind"); return (null, errors); }
        var poem = kind == CultureKinds.Poem;
        var riddles = kind == CultureKinds.Riddles;

        var title = Line(req.Title, TitleMin, TitleMax, true);
        if (title is null) errors.Add("title");
        var language = (req.Language ?? "").Trim();
        if (language.Length is 0 or > 20) errors.Add("language");
        var place = Optional(req.Place, PlaceMax, true, errors, "place");
        var when = Optional(req.When, WhenMax, true, errors, "when");
        if (when is not null && (poem || riddles)) errors.Add("when");

        var topics = (req.Topics ?? []).Select(t => t?.Trim() ?? "").Distinct().ToList();
        if (riddles ? topics.Count > 0 : topics.Count is < 1 or > CultureTopics.MaxPerItem || topics.Any(t => !CultureTopics.Exists(t))) errors.Add("topics");

        var verses = new List<(string, string)>();
        var asked = new List<(string, string, string, string)>();
        if (riddles)
        {
            if (req.Verses is { Count: > 0 }) errors.Add("verses");
            if (req.Riddles is not { Count: >= 1 and <= RiddlesMax } list) errors.Add("riddles");
            else
                foreach (var r in list)
                {
                    var (q, t, a, at) = (Line(r.Question, 1, QuestionMax, false), Line(r.Translation, 1, QuestionMax, false), Line(r.Answer, 1, AnswerMax, false), Line(r.AnswerTranslation, 1, AnswerMax, false));
                    if (q is null || t is null || a is null || at is null) { errors.Add("riddles"); break; }
                    asked.Add((q, t, a, at));
                }
        }
        else
        {
            if (req.Riddles is { Count: > 0 }) errors.Add("riddles");
            if (req.Verses is not { Count: >= 1 and <= VersesMax } list) errors.Add("verses");
            else
                foreach (var v in list)
                {
                    // La traduzione in italiano è obbligatoria, riga per riga.
                    var (t, tr) = (Line(v.Text, 1, LineMax, false), Line(v.Translation, 1, LineMax, false));
                    if (t is null || tr is null) { errors.Add("verses"); break; }
                    verses.Add((t, tr));
                }
        }

        AuthorSpec? newAuthor = null;
        string? relation = null, word = null;
        if (poem)
        {
            if ((req.AuthorId is null) == (req.NewAuthor is null)) errors.Add("author");
            else if (req.NewAuthor is { } na) newAuthor = Author(na, year, errors);
            relation = req.Relation;
            if (relation is null || !CultureRelations.All.Contains(relation)) { errors.Add("relation"); relation = null; }
            word = Optional(req.RelationWord, CultureRelations.WordMax, true, errors, "relationWord");
            if (relation != CultureRelations.Heir) word = null;
        }
        else if (req.AuthorId is not null || req.NewAuthor is not null || req.Relation is not null) errors.Add("author");

        var originKind = req.Origin?.Kind ?? "";
        if (!CultureOrigins.All.Contains(originKind)) errors.Add("origin");
        var note = Optional(req.Origin?.Note, CultureOrigins.NoteMax, false, errors, "origin");
        if (originKind == CultureOrigins.Printed && note is null && !errors.Contains("origin")) errors.Add("origin");

        var explanation = Paragraphs(req.Note, CultureContributions.ExplanationMax, errors, "note");

        if (errors.Count > 0) return (null, errors.Distinct().ToList());
        return (new ContributionForm(kind, title!, language, place, when, topics.OrderBy(CultureTopics.Order).ToList(), verses, asked, req.AuthorId, newAuthor,
            relation, word, originKind, note, req.Consent == true, explanation), errors);
    }

    /// <summary>Le righe di un contributo come si salvano (versi o indovinelli, in posizione 1, 2, 3…).</summary>
    public static List<CultureLine> Lines(string itemId, ContributionForm f) => f.Kind == CultureKinds.Riddles
        ? f.Riddles.Select((r, i) => new CultureLine { ItemId = itemId, Role = CultureLineRoles.Riddle, Position = i + 1, Text = r.Question, Translation = r.Translation, Answer = r.Answer, AnswerTranslation = r.AnswerTranslation }).ToList()
        : f.Verses.Select((v, i) => new CultureLine { ItemId = itemId, Role = CultureLineRoles.Verse, Position = i + 1, Text = v.Text, Translation = v.Translation }).ToList();

    public static string SearchOf(string title, IEnumerable<CultureLine> lines) =>
        CultureKeys.Search(title, lines.SelectMany(l => new[] { l.Text, l.Translation }));

    public static int Year(TimeProvider clock) => Limbas.Application.CulturePeriod.Today(clock.GetUtcNow()).Year;

}
