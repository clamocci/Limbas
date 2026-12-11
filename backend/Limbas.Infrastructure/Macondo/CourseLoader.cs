// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Contracts;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Macondo;

/// <summary>
/// Carica una lezione (`data/corsi/lezione-N/`: parole.tsv, verbi.tsv, frasi.tsv) come schede di corso. Si può rilanciare: ogni scheda si riconosce
/// dalla sua unità, le proposte e le scelte già fatte restano dove sono. Ogni parola si aggancia all'unità dell'archivio per testo **e** categoria
/// (la colonna `categoria` del file è quella dell'archivio); una parola che non c'è nell'archivio (porta, latte, olio, uno) vi si crea.
/// Ordine delle schede: i temi, poi i verbi, poi le frasi.
/// </summary>
public class CourseLoader(LimbasDb db)
{
    public record Result(int Cards, int NewCards, int NewWords);

    private const string WordsHeader = "tema\tparola\tcategoria\tforme_da_chiedere";
    private const string VerbsHeader = "verbo\tpersona\tpresente\tesempio";
    private const string PhrasesHeader = "n\tfrase\tsituazione";
    private const string VerbsTheme = "Verbi";
    private const string PhrasesTheme = "Frasi";

    private static readonly Dictionary<string, string> PersonKeys = new()
    {
        ["io"] = "1s", ["tu"] = "2s", ["lui, lei"] = "3s", ["noi"] = "1p", ["voi"] = "2p", ["loro"] = "3p",
    };

    private record Field(string Key, string Label, string? Hint, string? Example);
    private record Draft(string Theme, string Kind, string? Tense, Guid UnitId, Guid? WordUnitId, string? Situation, List<Field> Fields);

    public async Task<Result> LoadAsync(string directory, CancellationToken ct = default)
    {
        SourceException Invalid(string why) => new("invalid_payload", new[] { why });
        if (!Directory.Exists(directory)) throw new SourceException("file_not_found", directory);
        var lesson = int.TryParse(Regex.Match(Path.GetFileName(directory.TrimEnd('/', '\\')), @"(\d+)$", RegexOptions.None, TimeSpan.FromMilliseconds(250)).Value, out var n) ? n : 1;
        string[] Read(string name, string header)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path)) throw new SourceException("file_not_found", path);
            var lines = File.ReadAllLines(path, Encoding.UTF8).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
            if (lines.Length == 0 || lines[0] != header) throw Invalid($"{name}: intestazione attesa «{header.Replace('\t', ' ')}»");
            return lines.Skip(1).ToArray();
        }
        var words = Read("parole.tsv", WordsHeader).Select(l => l.Split('\t')).ToList();
        var verbs = Read("verbi.tsv", VerbsHeader).Select(l => l.Split('\t')).ToList();
        var phrases = Read("frasi.tsv", PhrasesHeader).Select(l => l.Split('\t')).ToList();
        if (words.Any(r => r.Length != 4) || verbs.Any(r => r.Length != 4) || phrases.Any(r => r.Length != 3))
            throw Invalid("righe con un numero di colonne sbagliato");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var archive = await db.Projects.SingleAsync(p => p.Slug == WordLoader.ProjectSlug, ct);
        var archiveUnits = await db.Units.Where(u => u.ProjectId == archive.Id).ToListAsync(ct);
        var courseUnits = await db.Units.Where(u => u.ProjectId == CourseProject.Id).ToListAsync(ct);
        var created = 0;

        Unit Archive(string text, string category)
        {
            text = TextRules.Normalize(text.Trim());
            category = category.Trim();
            var found = archiveUnits.FirstOrDefault(u => u.Text == text && u.Context == category);
            // Una parola aggiunta da una persona resta com'è (accesa o no la decide la sua prima forma approvata): la scheda punta a lei.
            if (found is not null) { if (!found.AddedByPeople) found.Active = true; return found; }
            // Fuori dall'elenco dei lemmi: si aggiunge in fondo (priorità 0, fuori dal nucleo), con la sezione che le spetta.
            found = new Unit { Id = Guid.NewGuid(), ProjectId = archive.Id, Text = text, Context = category, Section = WordLoader.SectionOf(category), Priority = 0, Active = true };
            db.Units.Add(found);
            archiveUnits.Add(found);
            created++;
            return found;
        }
        Unit Course(string text, string context, string theme, int position)
        {
            text = TextRules.Normalize(text.Trim());
            var found = courseUnits.FirstOrDefault(u => u.Text == text && u.Context == context);
            if (found is null)
            {
                found = new Unit { Id = Guid.NewGuid(), ProjectId = CourseProject.Id, Text = text, Context = context };
                db.Units.Add(found);
                courseUnits.Add(found);
            }
            found.Section = theme;
            found.Active = true;
            found.Priority = 100_000 - position;
            return found;
        }

        var drafts = new List<Draft>();
        foreach (var r in words)
        {
            var (theme, text, category, asked) = (r[0].Trim(), r[1], r[2].Trim(), r[3].Trim());
            if (theme.Length == 0 || text.Trim().Length == 0 || category.Length == 0) throw Invalid($"parole.tsv: riga incompleta ({text})");
            var word = Archive(text, category);
            if (asked.Length == 0) { drafts.Add(new Draft(theme, CourseProject.Word, null, word.Id, word.Id, null, [])); continue; }
            var (kind, fields) = WordFields(category, asked.Split(" / ").Select(x => x.Trim()).ToList(), text);
            drafts.Add(new Draft(theme, kind, null, Course(text, category, theme, drafts.Count + 1).Id, word.Id, null, fields));
        }
        foreach (var g in verbs.GroupBy(r => r[0].Trim()))
        {
            var fields = g.Select(r =>
            {
                if (!PersonKeys.TryGetValue(r[1].Trim(), out var key)) throw Invalid($"verbi.tsv: persona sconosciuta «{r[1]}»");
                return new Field(key, $"{r[1].Trim()} {r[2].Trim()}", null, r[3].Trim().Length == 0 ? null : r[3].Trim());
            }).ToList();
            if (fields.Select(f => f.Key).Distinct().Count() != fields.Count) throw Invalid($"verbi.tsv: persone doppie per «{g.Key}»");
            drafts.Add(new Draft(VerbsTheme, CourseProject.Verb, CourseProject.Present, Course(g.Key, CourseProject.Present, VerbsTheme, drafts.Count + 1).Id, Archive(g.Key, "verbo").Id, null, fields));
        }
        foreach (var r in phrases)
        {
            var text = TextRules.Normalize(r[1].Trim());
            if (text.Length == 0 || text.Length > TextRules.MaxPhraseLength) throw Invalid($"frasi.tsv: frase vuota o troppo lunga ({r[0]})");
            drafts.Add(new Draft(PhrasesTheme, CourseProject.Phrase, null, Course(text, "", PhrasesTheme, drafts.Count + 1).Id, null,
                r[2].Trim().Length == 0 ? null : r[2].Trim(), []));
        }
        await db.SaveChangesAsync(ct);          // le unità prima delle schede

        var cards = await db.CourseCards.Where(c => c.Lesson == lesson || drafts.Select(d => d.UnitId).Contains(c.UnitId)).ToListAsync(ct);
        var fieldRows = await db.CourseFields.Where(f => cards.Select(c => c.Id).Contains(f.CardId)).ToListAsync(ct);
        int added = 0;
        for (var i = 0; i < drafts.Count; i++)
        {
            var d = drafts[i];
            var card = cards.FirstOrDefault(c => c.UnitId == d.UnitId);
            if (card is null)
            {
                card = new CourseCard { Id = Guid.NewGuid(), UnitId = d.UnitId };
                db.CourseCards.Add(card);
                cards.Add(card);
                added++;
            }
            (card.Lesson, card.Position, card.Theme, card.Kind, card.Tense, card.WordUnitId, card.Situation) =
                (lesson, i + 1, d.Theme, d.Kind, d.Tense, d.WordUnitId, d.Situation);
            await db.SaveChangesAsync(ct);
            var have = fieldRows.Where(f => f.CardId == card.Id).ToList();
            foreach (var gone in have.Where(f => d.Fields.All(x => x.Key != f.Key))) db.CourseFields.Remove(gone);
            for (var p = 0; p < d.Fields.Count; p++)
            {
                var f = d.Fields[p];
                var row = have.FirstOrDefault(x => x.Key == f.Key);
                if (row is null) db.CourseFields.Add(row = new CourseField { CardId = card.Id, Key = f.Key });
                (row.Position, row.Label, row.Hint, row.Example) = (p + 1, f.Label, f.Hint, f.Example);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new Result(drafts.Count, added, created);
    }

    /// <summary>Senza «(m)» e «(f)»: il suggerimento del campo dice già se è maschile o femminile.</summary>
    private static string Bare(string label) => Regex.Replace(label, @"\s*\((m|f)\)$", "", RegexOptions.None, TimeSpan.FromMilliseconds(250));

    /// <summary>I campi di un nome o di un aggettivo, dalle forme che si chiedono («il cane / i cani», «buono / buona / buoni / buone»).</summary>
    private static (string Kind, List<Field> Fields) WordFields(string category, List<string> asked, string word)
    {
        SourceException Invalid() => new("invalid_payload", new[] { $"parole.tsv: forme da chiedere non valide per «{word}»" });
        var noun = category.StartsWith("nome", StringComparison.Ordinal);
        if (noun && asked.Count is 1 or 2)
        {
            // Un nome femminile si suggerisce «una / più di una».
            string[] hints = category.EndsWith(" f", StringComparison.Ordinal) ? ["una", "più di una"] : ["uno", "più di uno"];
            return (CourseProject.Noun, asked.Select((a, i) => new Field(i == 0 ? "sg" : "pl", a, asked.Count == 2 ? hints[i] : null, null)).ToList());
        }
        if (!noun && asked.Count == 4)
        {
            string[] keys = ["m_sg", "f_sg", "m_pl", "f_pl"], hints = ["uno, maschile", "una, femminile", "più di uno, maschile", "più di una, femminile"];
            return (CourseProject.Adjective, asked.Select((a, i) => new Field(keys[i], Bare(a), hints[i], null)).ToList());
        }
        if (!noun && asked.Count == 2)
            return (CourseProject.Adjective, asked.Select((a, i) => new Field(i == 0 ? "m" : "f", Bare(a), i == 0 ? "maschile" : "femminile", null)).ToList());
        throw Invalid();
    }
}
