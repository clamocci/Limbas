// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Limbas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Macondo;

// La parte del caricamento di «Cultura» che riguarda autori, argomenti e schede delle figure.
// Validazione severa: un campo scritto male o sconosciuto ferma tutto (un refuso come «comerà» non diventa «la fonte non lo dice»).
public partial class CultureLoader
{
    /// <summary>L'autore di una poesia come sta nel file. La chiave (nome, paese, anno di nascita, senza maiuscole né accenti) lo identifica.</summary>
    private sealed record AuthorSpec(string Name, string Place, int Born, bool BornApprox, int? Died, string? Bio, string? BioBy)
    {
        public (string Name, string Place, int Born) Key => (CultureKeys.Name(Name), CultureKeys.Place(Place), Born);
    }

    private static readonly string[] AuthorKeys = ["nome", "paese", "nato", "natoCirca", "morto", "chiEra", "raccontatoDa"];
    private static readonly string[] FigureKeys = ["nome", "riga", "comera", "chi", "quando", "passo", "parole"];
    private static readonly string[] QuoteKeys = ["testo", "pagina", "immagine"];
    private static readonly string[] WordKeys = ["parola", "lingua"];
    public const int MaxWordsPerFigure = 10;

    private static (int Position, string Name, string Summary, string? Looks, string? Threatens, string? WhenWhere, string? QuoteText, string? QuotePage, string? QuoteImageUrl)
        FigureKey(CultureFigure f) => (f.Position, f.Name, f.Summary, f.Looks, f.Threatens, f.WhenWhere, f.QuoteText, f.QuotePage, f.QuoteImageUrl);

    private static (int FigurePosition, int Position, string Word, string LanguageCode) WordKey(CultureFigureWord w) => (w.FigurePosition, w.Position, w.Word, w.LanguageCode);

    /// <summary>Un testo che, se c'è, non è vuoto: nei campi facoltativi una stringa vuota è un errore, il campo si toglie (la fonte tace).</summary>
    private static string? Optional(JsonElement obj, string key, int max, string file, string where)
    {
        if (!obj.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.String) throw Invalid(file, $"{where}: «{key}» deve essere un testo");
        var text = v.GetString()!;
        if (string.IsNullOrWhiteSpace(text)) throw Invalid(file, $"{where}: «{key}» è vuoto (se la fonte non lo dice, il campo si toglie)");
        if (text.Length > max) throw Invalid(file, $"{where}: «{key}» è più lungo di {max} caratteri");
        return text;
    }

    private static string Required(JsonElement obj, string key, int max, string file, string where) =>
        Optional(obj, key, max, file, where) ?? throw Invalid(file, $"{where}: manca «{key}»");

    private static void OnlyKnown(JsonElement obj, string[] known, string file, string where)
    {
        foreach (var p in obj.EnumerateObject())
            if (!known.Contains(p.Name)) throw Invalid(file, $"{where}: il campo «{p.Name}» non esiste");
    }

    private static AuthorSpec? Author(JsonElement element, string kind, string id, string file, int thisYear)
    {
        var has = element.TryGetProperty("autore", out var a) && a.ValueKind != JsonValueKind.Null;
        if (kind != CultureKinds.Poem)
            return has ? throw Invalid(file, $"{id}: «autore» c'è solo nelle poesie") : null;
        if (!has) throw Invalid(file, $"{id}: una poesia ha sempre il suo autore");
        var where = $"{id}, autore";
        if (a.ValueKind != JsonValueKind.Object) throw Invalid(file, $"{where}: deve essere un oggetto");
        OnlyKnown(a, AuthorKeys, file, where);
        int? Year(string key)
        {
            if (!a.TryGetProperty(key, out var y) || y.ValueKind == JsonValueKind.Null) return null;
            if (y.ValueKind != JsonValueKind.Number || !y.TryGetInt32(out var n) || n < 1000 || n > thisYear) throw Invalid(file, $"{where}: «{key}» deve essere un anno (1000-{thisYear})");
            return n;
        }
        var born = Year("nato") ?? throw Invalid(file, $"{where}: manca «nato»");
        var died = Year("morto");
        if (died < born) throw Invalid(file, $"{where}: «morto» non può essere prima di «nato»");
        var approx = false;
        if (a.TryGetProperty("natoCirca", out var c) && c.ValueKind != JsonValueKind.Null)
            approx = c.ValueKind is JsonValueKind.True or JsonValueKind.False ? c.GetBoolean() : throw Invalid(file, $"{where}: «natoCirca» deve essere vero o falso");
        var bio = Optional(a, "chiEra", 400, file, where);
        var by = Optional(a, "raccontatoDa", 120, file, where);
        if (by is not null && bio is null) throw Invalid(file, $"{where}: «raccontatoDa» senza «chiEra»");
        var name = Required(a, "nome", 120, file, where);
        var place = Required(a, "paese", 120, file, where);
        if (CultureKeys.Name(name).Length == 0 || CultureKeys.Place(place).Length == 0) throw Invalid(file, $"{where}: nome e paese non possono essere vuoti");
        return new AuthorSpec(name.Trim(), place.Trim(), born, approx, died, bio, by);
    }

    private static List<string> Topics(JsonElement element, string kind, string id, string file)
    {
        if (!element.TryGetProperty("argomenti", out var list) || list.ValueKind == JsonValueKind.Null) return [];
        if (!CultureKinds.WithTopics.Contains(kind)) throw Invalid(file, $"{id}: gli argomenti ci sono solo per poesie, filastrocche, canti e ninne nanne");
        if (list.ValueKind != JsonValueKind.Array) throw Invalid(file, $"{id}: «argomenti» deve essere un elenco");
        var result = new List<string>();
        foreach (var t in list.EnumerateArray())
        {
            var key = t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (!CultureTopics.Exists(key)) throw Invalid(file, $"{id}: l'argomento «{key ?? t.GetRawText()}» non è nell'elenco ({string.Join(", ", CultureTopics.All.Select(x => x.Key))})");
            if (result.Contains(key!)) throw Invalid(file, $"{id}: l'argomento «{key}» è scritto due volte");
            result.Add(key!);
        }
        if (result.Count > CultureTopics.MaxPerItem) throw Invalid(file, $"{id}: al massimo {CultureTopics.MaxPerItem} argomenti");
        return result;
    }

    /// <summary>Le figure di una curiosità: schede (oggetti) o, nel vecchio formato, coppie [nome, descrizione] che diventano una scheda con la sola riga breve.</summary>
    private static (List<CultureFigure>, List<CultureFigureWord>) Figures(JsonElement element, string id, string file, HashSet<string> languages)
    {
        var figures = new List<CultureFigure>();
        var words = new List<CultureFigureWord>();
        if (!element.TryGetProperty("figure", out var list) || list.ValueKind == JsonValueKind.Null) return (figures, words);
        if (list.ValueKind != JsonValueKind.Array) throw Invalid(file, $"{id}: «figure» deve essere un elenco");
        foreach (var f in list.EnumerateArray())
        {
            var position = figures.Count + 1;
            var where = $"{id}, figura {position}";
            CultureFigure figure;
            if (f.ValueKind == JsonValueKind.Array)
            {
                if (f.GetArrayLength() != 2 || f[0].ValueKind != JsonValueKind.String || f[1].ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(f[0].GetString()) || string.IsNullOrWhiteSpace(f[1].GetString()))
                    throw Invalid(file, $"{where}: una figura è una scheda {{nome, riga, …}} o una coppia [nome, descrizione], tutte e due scritte");
                string name = f[0].GetString()!, summary = f[1].GetString()!;
                if (name.Length > 120 || summary.Length > 500) throw Invalid(file, $"{where}: nome o descrizione troppo lunghi");
                figure = new CultureFigure { ItemId = id, Position = position, Name = name, Summary = summary };
            }
            else if (f.ValueKind == JsonValueKind.Object)
            {
                OnlyKnown(f, FigureKeys, file, where);
                figure = new CultureFigure
                {
                    ItemId = id, Position = position, Name = Required(f, "nome", 120, file, where), Summary = Required(f, "riga", 500, file, where),
                    Looks = Optional(f, "comera", 1000, file, where), Threatens = Optional(f, "chi", 500, file, where), WhenWhere = Optional(f, "quando", 300, file, where),
                };
                if (f.TryGetProperty("passo", out var q) && q.ValueKind != JsonValueKind.Null)
                {
                    if (q.ValueKind != JsonValueKind.Object) throw Invalid(file, $"{where}: «passo» deve essere un oggetto");
                    OnlyKnown(q, QuoteKeys, file, where + ", passo");
                    figure.QuoteText = Required(q, "testo", 1500, file, where + ", passo");
                    figure.QuotePage = Scalar(q, "pagina") is { } page && !string.IsNullOrWhiteSpace(page) && page.Length <= 40 ? page : throw Invalid(file, $"{where}, passo: manca «pagina» (al massimo 40 caratteri)");
                    figure.QuoteImageUrl = Required(q, "immagine", 500, file, where + ", passo");
                    if (!IsWebAddress(figure.QuoteImageUrl)) throw Invalid(file, $"{where}, passo: «immagine» non è un indirizzo web");
                }
                if (f.TryGetProperty("parole", out var ws) && ws.ValueKind != JsonValueKind.Null)
                {
                    if (ws.ValueKind != JsonValueKind.Array || ws.GetArrayLength() > MaxWordsPerFigure) throw Invalid(file, $"{where}: «parole» è un elenco di al massimo {MaxWordsPerFigure} parole");
                    foreach (var w in ws.EnumerateArray())
                    {
                        if (w.ValueKind != JsonValueKind.Object) throw Invalid(file, $"{where}: ogni parola è {{parola, lingua}}");
                        OnlyKnown(w, WordKeys, file, where + ", parole");
                        var word = Required(w, "parola", 60, file, where + ", parole");
                        var language = Required(w, "lingua", 20, file, where + ", parole");
                        if (!languages.Contains(language)) throw Invalid(file, $"{where}: lingua «{language}» sconosciuta nelle parole");
                        if (words.Any(x => x.FigurePosition == position && x.LanguageCode == language && CultureKeys.Fold(x.Word) == CultureKeys.Fold(word)))
                            throw Invalid(file, $"{where}: la parola «{word}» è scritta due volte");
                        words.Add(new CultureFigureWord { ItemId = id, FigurePosition = position, Position = words.Count(x => x.FigurePosition == position) + 1, Word = word, LanguageCode = language });
                    }
                }
            }
            else throw Invalid(file, $"{where}: una figura è una scheda o una coppia");
            if (figures.Any(x => CultureKeys.Fold(x.Name) == CultureKeys.Fold(figure.Name))) throw Invalid(file, $"{where}: il nome «{figure.Name}» è già una figura di questa curiosità");
            figures.Add(figure);
        }
        return (figures, words);
    }

    /// <summary>Trova o crea gli autori degli elementi da caricare: stessa chiave = stesso autore, mai un doppione e mai uno spostamento.</summary>
    private async Task<(Dictionary<(string, string, int), Guid> Ids, int Added)> ResolveAuthors(List<Parsed> wanted, DateTimeOffset now, CancellationToken ct)
    {
        var specs = new Dictionary<(string Name, string Place, int Born), AuthorSpec>();
        foreach (var w in wanted.Where(x => x.Author is not null))
        {
            var s = w.Author!;
            if (!specs.TryGetValue(s.Key, out var seen)) { specs[s.Key] = s; continue; }
            if (seen.BornApprox != s.BornApprox || (seen.Died is not null && s.Died is not null && seen.Died != s.Died)
                || (seen.Bio is not null && s.Bio is not null && seen.Bio != s.Bio) || (seen.BioBy is not null && s.BioBy is not null && seen.BioBy != s.BioBy))
                throw Invalid(w.Item.SourceFile, $"{w.Item.Id}: l'autore «{s.Name}» è scritto due volte con dati diversi");
            specs[s.Key] = seen with { Died = seen.Died ?? s.Died, Bio = seen.Bio ?? s.Bio, BioBy = seen.BioBy ?? s.BioBy };
        }
        var ids = new Dictionary<(string, string, int), Guid>();
        if (specs.Count == 0) return (ids, 0);
        var names = specs.Keys.Select(k => k.Name).Distinct().ToList();
        var have = (await db.CultureAuthors.Where(a => names.Contains(a.NameKey)).ToListAsync(ct)).ToDictionary(a => (a.NameKey, a.PlaceKey, a.BornYear));
        var added = 0;
        foreach (var (key, spec) in specs)
        {
            if (have.TryGetValue(key, out var found))
            {
                // Il file completa ciò che sa (morte, «chi era»), non cancella niente.
                var changed = false;
                if (spec.Died is { } died && found.DiedYear != died) { found.DiedYear = died; changed = true; }
                if (spec.Bio is not null && (found.Bio, found.BioBy) != (spec.Bio, spec.BioBy)) { found.Bio = spec.Bio; found.BioBy = spec.BioBy; changed = true; }
                if (spec.BornApprox && !found.BornApprox) { found.BornApprox = true; changed = true; }
                if (changed) found.UpdatedAt = now;
                ids[key] = found.Id;
                continue;
            }
            var author = new CultureAuthor
            {
                Id = Guid.NewGuid(), Name = spec.Name, Place = spec.Place, BornYear = spec.Born, BornApprox = spec.BornApprox, DiedYear = spec.Died,
                Bio = spec.Bio, BioBy = spec.BioBy, ShowBio = true, NameKey = key.Name, PlaceKey = key.Place, CreatedAt = now, UpdatedAt = now,
            };
            db.CultureAuthors.Add(author);
            ids[key] = author.Id;
            added++;
        }
        return (ids, added);
    }
}
