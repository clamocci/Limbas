// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using System.Text.RegularExpressions;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Macondo;

/// <summary>
/// Carica i contenuti di «Cultura» da `data/cultura/*.json` (`make cultura`). Si può rilanciare: un elemento si riconosce dal suo id.
/// Entrano solo gli elementi con `verificato: true` **e** con una fonte completa (autore, opera, anno, pagina, indirizzo della pagina originale, licenza ammessa):
/// gli altri si ignorano, si contano e si stampano. Un elemento tolto dal file (o non più verificato) si spegne, non si cancella.
/// Le poesie portano il loro autore (nome, paese e anno di nascita, senza maiuscole né accenti, sono la chiave: ricaricare non lo duplica né lo sposta).
/// I testi non si toccano: né accenti, né grafia, né spazi (le fonti antiche si copiano come sono). Una forma del file sbagliata
/// (tipo, lingua, versi mancanti) ferma tutto e non scrive niente.
/// </summary>
public partial class CultureLoader(LimbasDb db, TimeProvider clock)
{
    public const string NotVerified = "non verificato";
    public const string NoSource = "senza fonte";
    public const string NoText = "senza testo";
    /// <summary>Le parole che sono rotte di `/v1/culture/…`: un elemento con questo id non si potrebbe leggere.</summary>
    public static readonly string[] ReservedIds = ["items", "authors"];

    public record Skipped(string File, string Id, string Reason);
    public record Result(int Added, int Updated, int Unchanged, int SwitchedOff, IReadOnlyList<Skipped> Ignored, int AuthorsAdded = 0);

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,78}$", RegexOptions.None, 250)] private static partial Regex IdRule();

    /// <summary>Un elemento letto dal file, con tutto ciò che gli appartiene (righe, argomenti, schede delle figure, autore).</summary>
    private record Parsed(CultureItem Item, List<CultureLine> Lines, List<string> Topics, List<CultureFigure> Figures, List<CultureFigureWord> Words, AuthorSpec? Author);

    /// <summary>`path` è un file `.json` o una cartella: si leggono tutti i `.json` che contiene, in ordine di nome.</summary>
    public async Task<Result> LoadAsync(string path, CancellationToken ct = default)
    {
        var files = File.Exists(path) ? [path]
            : Directory.Exists(path) ? Directory.GetFiles(path, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToArray()
            : throw new SourceException("file_not_found", path);
        if (files.Length == 0) throw new SourceException("file_not_found", Path.Combine(path, "*.json"));

        // Prima si legge e si controlla tutto: una forma sbagliata ferma il caricamento senza scrivere niente.
        var now = clock.GetUtcNow();
        now = new DateTimeOffset(now.Ticks - now.Ticks % 10, now.Offset);     // il database tiene i microsecondi
        var languages = (await db.Languages.AsNoTracking().Select(l => l.Code).ToListAsync(ct)).ToHashSet();
        var ignored = new List<Skipped>();
        var wanted = new List<Parsed>();
        var counter = 0;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            using var doc = ParseFile(file, name);
            var shared = doc.RootElement.TryGetProperty("fonte", out var s) && s.ValueKind == JsonValueKind.Object ? s : (JsonElement?)null;
            if (!doc.RootElement.TryGetProperty("elementi", out var elements) || elements.ValueKind != JsonValueKind.Array) throw Invalid(name, "manca l'elenco «elementi»");
            foreach (var element in elements.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) throw Invalid(name, "un elemento non è un oggetto");
                var id = element.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString()! : "";
                if (!(element.TryGetProperty("verificato", out var ok) && ok.ValueKind == JsonValueKind.True)) { ignored.Add(new Skipped(name, Label(id), NotVerified)); continue; }
                var source = Source(element, shared, name, id);
                if (source is null) { ignored.Add(new Skipped(name, Label(id), NoSource)); continue; }
                var parsed = Element(element, id, name, source, languages, now.AddTicks(10L * ++counter), now.Year, out var empty);
                if (empty) { ignored.Add(new Skipped(name, id, NoText)); continue; }
                if (wanted.Any(w => w.Item.Id == id)) throw Invalid(name, $"l'id «{id}» è scritto due volte");
                wanted.Add(parsed!);
            }
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var loadedFiles = files.Select(Path.GetFileName).ToHashSet();
        var ids = wanted.Select(w => w.Item.Id).ToList();
        // Le righe si bloccano prima di leggerle: una correzione dal sito salvata mentre si carica non deve essere riscritta.
        var lockIds = ids.ToArray();
        var lockFiles = loadedFiles.ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.culture_items WHERE \"Id\" = ANY({lockIds}) OR \"SourceFile\" = ANY({lockFiles}) ORDER BY \"Id\" FOR UPDATE", ct);
        var existing = await db.CultureItems.Where(i => ids.Contains(i.Id) || loadedFiles.Contains(i.SourceFile)).ToDictionaryAsync(i => i.Id, ct);
        var oldLines = (await db.CultureLines.AsNoTracking().Where(l => existing.Keys.Contains(l.ItemId)).ToListAsync(ct))
            .GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.OrderBy(l => l.Role, StringComparer.Ordinal).ThenBy(l => l.Position).ToList());
        var oldTopics = (await db.CultureItemTopics.AsNoTracking().Where(t => existing.Keys.Contains(t.ItemId)).ToListAsync(ct))
            .GroupBy(t => t.ItemId).ToDictionary(g => g.Key, g => g.Select(t => t.Topic).OrderBy(t => t, StringComparer.Ordinal).ToList());
        var oldFigures = (await db.CultureFigures.AsNoTracking().Where(f => existing.Keys.Contains(f.ItemId)).ToListAsync(ct))
            .GroupBy(f => f.ItemId).ToDictionary(g => g.Key, g => g.OrderBy(f => f.Position).Select(FigureKey).ToList());
        var oldWords = (await db.CultureFigureWords.AsNoTracking().Where(f => existing.Keys.Contains(f.ItemId)).ToListAsync(ct))
            .GroupBy(f => f.ItemId).ToDictionary(g => g.Key, g => g.OrderBy(f => f.FigurePosition).ThenBy(f => f.Position).Select(WordKey).ToList());
        var authors = await ResolveAuthors(wanted, now, ct);

        int added = 0, updated = 0, unchanged = 0;
        foreach (var w in wanted)
        {
            if (w.Author is { } spec) w.Item.AuthorId = authors.Ids[spec.Key];
            if (!existing.TryGetValue(w.Item.Id, out var have))
            {
                w.Item.UpdatedAt = w.Item.LoadedAt;
                db.CultureItems.Add(w.Item);
                db.CultureLines.AddRange(w.Lines);
                db.CultureItemTopics.AddRange(w.Topics.Select(t => new CultureItemTopic { ItemId = w.Item.Id, Topic = t }));
                db.CultureFigures.AddRange(w.Figures);
                db.CultureFigureWords.AddRange(w.Words);
                added++;
                continue;
            }
            if (have.SourceFile != w.Item.SourceFile) throw Invalid(w.Item.SourceFile, $"l'id «{w.Item.Id}» è già del file {have.SourceFile}");
            // Corretto da un curatore dal sito: il testo del file non lo riscrive. Torna acceso se era sparito dal file.
            if (have.CorrectedAt is not null)
            {
                if (!have.Active && have.DecisionNote is null) { have.Active = true; have.UpdatedAt = now; updated++; } else unchanged++;
                continue;
            }
            var changed = !Same(have, w.Item);
            if (changed) Copy(w.Item, have);
            // Spento perché sparito dal file: torna acceso. Tolto dallo staff (ha un motivo): resta tolto.
            if (!have.Active && have.DecisionNote is null) { have.Active = true; changed = true; }
            var before = oldLines.GetValueOrDefault(have.Id) ?? [];
            var after = w.Lines.OrderBy(l => l.Role, StringComparer.Ordinal).ThenBy(l => l.Position).ToList();
            if (!before.SequenceEqual(after, LineComparer.Instance))
            {
                await db.CultureLines.Where(l => l.ItemId == have.Id).ExecuteDeleteAsync(ct);
                db.CultureLines.AddRange(after);
                changed = true;
            }
            var topics = w.Topics.OrderBy(t => t, StringComparer.Ordinal).ToList();
            if (!(oldTopics.GetValueOrDefault(have.Id) ?? []).SequenceEqual(topics))
            {
                await db.CultureItemTopics.Where(t => t.ItemId == have.Id).ExecuteDeleteAsync(ct);
                db.CultureItemTopics.AddRange(topics.Select(t => new CultureItemTopic { ItemId = have.Id, Topic = t }));
                changed = true;
            }
            if (!(oldFigures.GetValueOrDefault(have.Id) ?? []).SequenceEqual(w.Figures.Select(FigureKey))
                || !(oldWords.GetValueOrDefault(have.Id) ?? []).SequenceEqual(w.Words.Select(WordKey)))
            {
                await db.CultureFigures.Where(f => f.ItemId == have.Id).ExecuteDeleteAsync(ct);       // le parole seguono (cascata)
                db.CultureFigures.AddRange(w.Figures);
                db.CultureFigureWords.AddRange(w.Words);
                changed = true;
            }
            if (changed) { have.UpdatedAt = now; updated++; } else unchanged++;
        }

        // Ciò che era nei file e non c'è più (o non è più verificato) si spegne: mai una cancellazione.
        var off = 0;
        foreach (var gone in existing.Values.Where(i => i.Active && loadedFiles.Contains(i.SourceFile) && !ids.Contains(i.Id)))
        {
            gone.Active = false;
            gone.UpdatedAt = now;
            off++;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new Result(added, updated, unchanged, off, ignored, authors.Added);
    }

    private static string Label(string id) => id.Length == 0 ? "(senza id)" : id;
    private static SourceException Invalid(string file, string why) => new("invalid_payload", new[] { $"{file}: {why}" });

    private static JsonDocument ParseFile(string file, string name)
    {
        try { return JsonDocument.Parse(File.ReadAllText(file, System.Text.Encoding.UTF8)); }
        catch (JsonException e) { throw Invalid(name, "JSON non valido (" + e.Message + ")"); }
    }

    /// <summary>La fonte dell'elemento: i campi dell'elemento vincono su quelli del file. Senza uno dei campi obbligatori non c'è fonte.</summary>
    private static Dictionary<string, string>? Source(JsonElement element, JsonElement? shared, string file, string id)
    {
        string? Find(string key)
        {
            if (element.TryGetProperty("fonte", out var own) && own.ValueKind == JsonValueKind.Object && Scalar(own, key) is { } v) return v;
            return shared is { } s ? Scalar(s, key) : null;
        }
        var found = new Dictionary<string, string>();
        foreach (var key in new[] { "autore", "opera", "anno", "pagina", "immagine", "licenza" })
        {
            if (Find(key) is not { } value || string.IsNullOrWhiteSpace(value)) return null;
            found[key] = value;
        }
        if (!int.TryParse(found["anno"], out var year) || year is < 1 or > 2100) return null;
        if (!CultureKinds.Licences.Contains(found["licenza"])) return null;
        if (!IsWebAddress(found["immagine"])) return null;
        foreach (var key in new[] { "editore", "copia" })
            if (Find(key) is { } value && !string.IsNullOrWhiteSpace(value)) found[key] = value;
        if (found.TryGetValue("copia", out var copy) && !IsWebAddress(copy)) throw Invalid(file, $"{id}: l'indirizzo della copia non è un indirizzo web");
        return found;
    }

    private static bool IsWebAddress(string value) => Uri.TryCreate(value, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    /// <summary>Una stringa o un numero del JSON, come testo.</summary>
    private static string? Scalar(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null } : null;

    private static string? Text(JsonElement obj, string key, int max, string file, string id, bool required = false)
    {
        if (!obj.TryGetProperty(key, out var v) || v.ValueKind == JsonValueKind.Null)
            return required ? throw Invalid(file, $"{id}: manca «{key}»") : null;
        if (v.ValueKind != JsonValueKind.String) throw Invalid(file, $"{id}: «{key}» deve essere un testo");
        var text = v.GetString()!;
        if (string.IsNullOrWhiteSpace(text)) return required ? throw Invalid(file, $"{id}: manca «{key}»") : null;
        if (text.Length > max) throw Invalid(file, $"{id}: «{key}» è più lungo di {max} caratteri");
        return text;
    }

    private static Parsed? Element(JsonElement element, string id, string file, Dictionary<string, string> source, HashSet<string> languages, DateTimeOffset loadedAt, int thisYear, out bool noText)
    {
        noText = false;
        if (!IdRule().IsMatch(id)) throw Invalid(file, $"id «{id}» non valido (minuscole, cifre e trattini)");
        if (ReservedIds.Contains(id)) throw Invalid(file, $"id «{id}» riservato (è una rotta del sito)");
        if (id.StartsWith(CultureContributions.IdPrefix, StringComparison.Ordinal)) throw Invalid(file, $"id «{id}» riservato (i contributi delle persone cominciano con «{CultureContributions.IdPrefix}»)");
        var kind = Text(element, "tipo", 20, file, id, true)!;
        if (!CultureKinds.All.Contains(kind)) throw Invalid(file, $"{id}: tipo «{kind}» sconosciuto");
        var language = Text(element, "lingua", 20, file, id, true)!;
        if (!languages.Contains(language)) throw Invalid(file, $"{id}: lingua «{language}» sconosciuta");
        string? from = null, to = null;
        if (element.TryGetProperty("periodo", out var period) && period.ValueKind == JsonValueKind.Object)
        {
            from = Text(period, "dal", 5, file, id, true);
            to = Text(period, "al", 5, file, id, true);
            if (CulturePeriod.Parse(from) is null || CulturePeriod.Parse(to) is null) throw Invalid(file, $"{id}: il periodo va scritto «MM-GG»");
        }
        var item = new CultureItem
        {
            Id = id, Kind = kind, Title = Text(element, "titolo", 200, file, id, true)!, LanguageCode = language,
            Place = Text(element, "paese", 120, file, id), PeriodFrom = from, PeriodTo = to, When = Text(element, "quando", 80, file, id),
            Intro = Text(element, "introduzione", 4000, file, id), Preview = Text(element, "anteprima", 500, file, id), Note = Text(element, "nota", 1000, file, id),
            SourceAuthor = Cut(source["autore"], 200, file, id), SourceWork = Cut(source["opera"], 300, file, id),
            SourcePublisher = source.TryGetValue("editore", out var publisher) ? Cut(publisher, 200, file, id) : null,
            SourceYear = int.Parse(source["anno"]), SourcePage = Cut(source["pagina"], 40, file, id), SourceImageUrl = Cut(source["immagine"], 500, file, id),
            SourceCopyUrl = source.TryGetValue("copia", out var copy) ? Cut(copy, 500, file, id) : null,
            License = source["licenza"], SourceFile = file, Active = true, LoadedAt = loadedAt, UpdatedAt = loadedAt,
        };
        var lines = new List<CultureLine>();
        var figures = new List<CultureFigure>();
        var words = new List<CultureFigureWord>();
        switch (kind)
        {
            case CultureKinds.Riddles:
                lines.AddRange(Riddles(element, id, file));
                break;
            case CultureKinds.Curiosity:
                (figures, words) = Figures(element, id, file, languages);
                if (item.Intro is null && figures.Count == 0) { noText = true; return null; }
                break;
            default:
                lines.AddRange(Pairs(element, "versi", CultureLineRoles.Verse, true, id, file));
                lines.AddRange(Pairs(element, "seNonAprono", CultureLineRoles.Alternative, false, id, file));
                lines.AddRange(Pairs(element, "paroleDaRicordare", CultureLineRoles.Word, false, id, file));
                break;
        }
        var author = Author(element, kind, id, file, thisYear);
        var topics = Topics(element, kind, id, file);
        item.SearchText = CultureKeys.Search(item.Title, lines.Where(l => l.Role is CultureLineRoles.Verse or CultureLineRoles.Riddle).SelectMany(l => new[] { l.Text, l.Translation }));
        return new Parsed(item, lines, topics, figures, words, author);
    }

    private static string Cut(string value, int max, string file, string id) =>
        value.Length <= max ? value : throw Invalid(file, $"{id}: un campo della fonte è più lungo di {max} caratteri");

    /// <summary>Righe in coppia: [testo, traduzione], tutte e due non vuote.</summary>
    private static IEnumerable<CultureLine> Pairs(JsonElement element, string key, string role, bool required, string id, string file)
    {
        if (!element.TryGetProperty(key, out var list) || list.ValueKind == JsonValueKind.Null)
            return required ? throw Invalid(file, $"{id}: manca «{key}»") : [];
        if (list.ValueKind != JsonValueKind.Array || (required && list.GetArrayLength() == 0)) throw Invalid(file, $"{id}: «{key}» deve essere un elenco di coppie");
        var result = new List<CultureLine>();
        foreach (var pair in list.EnumerateArray())
        {
            if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2
                || pair[0].ValueKind != JsonValueKind.String || pair[1].ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(pair[0].GetString()) || string.IsNullOrWhiteSpace(pair[1].GetString()))
                throw Invalid(file, $"{id}: ogni riga di «{key}» è una coppia [testo, traduzione], tutte e due scritte");
            string a = pair[0].GetString()!, b = pair[1].GetString()!;
            if (a.Length > 1000 || b.Length > 1000) throw Invalid(file, $"{id}: una riga di «{key}» è più lunga di 1000 caratteri");
            result.Add(new CultureLine { ItemId = id, Role = role, Position = result.Count + 1, Text = a, Translation = b });
        }
        return result;
    }

    private static IEnumerable<CultureLine> Riddles(JsonElement element, string id, string file)
    {
        if (!element.TryGetProperty("voci", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0) throw Invalid(file, $"{id}: manca l'elenco «voci»");
        var result = new List<CultureLine>();
        foreach (var r in list.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object) throw Invalid(file, $"{id}: un indovinello non è un oggetto");
            result.Add(new CultureLine
            {
                ItemId = id, Role = CultureLineRoles.Riddle, Position = result.Count + 1,
                Text = Text(r, "domanda", 1000, file, id, true)!, Translation = Text(r, "italiano", 1000, file, id, true)!,
                Answer = Text(r, "risposta", 500, file, id, true), AnswerTranslation = Text(r, "rispostaItaliano", 500, file, id, true),
            });
        }
        return result;
    }

    private static bool Same(CultureItem a, CultureItem b) =>
        (a.Kind, a.Title, a.LanguageCode, a.Place, a.PeriodFrom, a.PeriodTo, a.When, a.Intro, a.Preview, a.Note, a.SourceAuthor, a.SourceWork, a.SourcePublisher,
         a.SourceYear, a.SourcePage, a.SourceImageUrl, a.SourceCopyUrl, a.License, a.AuthorId, a.SearchText)
        == (b.Kind, b.Title, b.LanguageCode, b.Place, b.PeriodFrom, b.PeriodTo, b.When, b.Intro, b.Preview, b.Note, b.SourceAuthor, b.SourceWork, b.SourcePublisher,
            b.SourceYear, b.SourcePage, b.SourceImageUrl, b.SourceCopyUrl, b.License, b.AuthorId, b.SearchText);

    private static void Copy(CultureItem from, CultureItem to) =>
        (to.Kind, to.Title, to.LanguageCode, to.Place, to.PeriodFrom, to.PeriodTo, to.When, to.Intro, to.Preview, to.Note, to.SourceAuthor, to.SourceWork, to.SourcePublisher,
         to.SourceYear, to.SourcePage, to.SourceImageUrl, to.SourceCopyUrl, to.License, to.AuthorId, to.SearchText)
        = (from.Kind, from.Title, from.LanguageCode, from.Place, from.PeriodFrom, from.PeriodTo, from.When, from.Intro, from.Preview, from.Note, from.SourceAuthor, from.SourceWork,
           from.SourcePublisher, from.SourceYear, from.SourcePage, from.SourceImageUrl, from.SourceCopyUrl, from.License, from.AuthorId, from.SearchText);

    private sealed class LineComparer : IEqualityComparer<CultureLine>
    {
        public static readonly LineComparer Instance = new();
        public bool Equals(CultureLine? x, CultureLine? y) => x is not null && y is not null
            && (x.ItemId, x.Role, x.Position, x.Text, x.Translation, x.Answer, x.AnswerTranslation) == (y.ItemId, y.Role, y.Position, y.Text, y.Translation, y.Answer, y.AnswerTranslation);
        public int GetHashCode(CultureLine l) => HashCode.Combine(l.ItemId, l.Role, l.Position, l.Text);
    }
}
