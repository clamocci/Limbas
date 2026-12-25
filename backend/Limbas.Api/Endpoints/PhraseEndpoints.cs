// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Metrics;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// «Frasi e proverbi»: modi di dire e proverbi (li manda chiunque, con la fonte) e frasi di tutti i giorni
/// (l'elenco è dei curatori, le traduzioni arrivano come le parole). Voce, revisione e segnalazioni sono quelle di sempre.
/// </summary>
public static class PhraseEndpoints
{
    public const string CacheKey = "public:phrases";
    public const int MeaningMax = 500;
    public const int LiteralMax = 300;
    public const int SituationMax = 40;

    public record Source(string Kind, string? Place, string? BookTitle, string? BookAuthor, string? BookPage);
    /// <summary>La stessa grafia nella stessa lingua: una riga sola, con tutti i paesi che l'hanno mandata.</summary>
    public record Saying(Guid Id, Guid UnitId, string Kind, string Text, string Language, string LanguageName, string Meaning, string? Literal, string? Usage,
        DateTimeOffset ApprovedAt, IReadOnlyList<PublicEndpoints.Form> Forms, IReadOnlyList<Source> Sources);
    public record Phrase(Guid Id, string Italian, string Situation, IReadOnlyList<PublicEndpoints.Form> Forms);
    public record Everything(IReadOnlyList<Saying> Sayings, IReadOnlyList<Phrase> Daily)
    {
        private (string Text, string Meaning)[]? _folded;
        /// <summary>Testo e significato senza accenti, nell'ordine di <see cref="Sayings"/>: calcolati una volta per copia in cache.</summary>
        internal (string Text, string Meaning)[] Folded =>
            _folded ??= [.. Sayings.Select(s => (PublicEndpoints.Fold(s.Text), PublicEndpoints.Fold(s.Meaning)))];
    }
    /// <summary>`Credit` c'è solo per i modi di dire importati: la pagina scrive fonte e licenza (o «proprietà riservata»).</summary>
    public record Found(Guid Id, string Kind, string Text, string Meaning, string Language, string LanguageName, string? Place, bool Voice, Credit? Credit);

    public record PhraseRequest(string? Italian, string? Situation);
    public record PermissionRequest(string? Title, string? Author, string? Note);

    public static void MapPhrases(this IEndpointRouteBuilder app)
    {
        var read = app.MapGroup("/v1/phrases").RequireRateLimiting(PublicEndpoints.Policy);

        // Tutto insieme, come l'archivio: schede, ricerca e filtri li fa la pagina.
        // ponytail: una risposta sola finché i modi di dire sono qualche migliaio; oltre si pagina.
        read.MapGet("", async (HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            PublicEndpoints.Cache(ctx);
            return Results.Ok(await All(db, cache, config, ct));
        });

        // La pagina di un modo di dire: approvato per tutti; in attesa o rifiutato solo per chi l'ha mandato.
        read.MapGet("/saying/{id:guid}", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, IMemoryCache cache, IConfiguration config,
            Metrics.MetricsRecorder metrics, CancellationToken ct) =>
        {
            var all = await All(db, cache, config, ct);
            if (all.Sayings.FirstOrDefault(s => s.Forms.Any(f => f.Id == id)) is { } found)
            {
                PublicEndpoints.Cache(ctx);
                metrics.View(ctx, "scheda_modo", found.Id.ToString());
                return Results.Ok(new { status = "approved", saying = found, elsewhere = all.Sayings.Where(s => s.UnitId == found.UnitId && s.Id != found.Id) });
            }

            var user = await SessionCookie.UserAsync(ctx, auth);
            var row = user is null ? null : await (from p in db.Proposals.AsNoTracking()
                                                   join d in db.Sayings on p.Id equals d.ProposalId
                                                   join l in db.Languages on p.LanguageCode equals l.Code
                                                   where p.Id == id && p.AuthorId == user.Id && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Rejected)
                                                   select new { p, d, l.Name }).SingleOrDefaultAsync(ct);
            if (row is null) return Results.NotFound(new { error = "not_found" });
            ctx.Response.Headers.CacheControl = "no-store";
            // La sua voce in attesa la riascolta solo lui (l'indirizzo dell'audio controlla di nuovo chi chiede).
            var heard = await db.Recordings.AsNoTracking().Where(r => r.ProposalId == id && r.Status == RecordingStatus.Pending && r.AuthorId == row.p.AuthorId)
                .Select(r => new PublicEndpoints.Voice(r.Id, r.Place)).ToListAsync(ct);
            var form = new PublicEndpoints.Form(row.p.Text, row.p.LanguageCode, row.Name, row.p.Place, row.p.Id, heard);
            return Results.Ok(new
            {
                status = row.p.Status == ProposalStatus.Pending ? "pending" : "rejected",
                reason = row.p.RejectionReason,
                saying = new Saying(row.p.Id, row.p.UnitId, row.d.Kind, row.p.Text, row.p.LanguageCode, row.Name, row.d.Meaning, row.d.Literal, row.d.Usage,
                    row.p.CreatedAt, [form], [SourceOf(row.d, row.p.Place)]),
                elsewhere = all.Sayings.Where(s => s.UnitId == row.p.UnitId),
            });
        });

        // Una frase di tutti i giorni, con la stessa forma di /v1/word: la pagina è quella della parola.
        read.MapGet("/daily/{id:guid}", async (Guid id, HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, Metrics.MetricsRecorder metrics, CancellationToken ct) =>
        {
            var phrase = (await All(db, cache, config, ct)).Daily.FirstOrDefault(p => p.Id == id);
            if (phrase is null) return Results.NotFound(new { error = "unknown_word" });
            PublicEndpoints.Cache(ctx);
            metrics.View(ctx, "scheda_frase", phrase.Id.ToString());
            return Results.Ok(new { results = new[] { new PublicEndpoints.Meaning(phrase.Id, phrase.Italian, phrase.Situation, null, phrase.Forms) } });
        });

        app.MapPost("/v1/sayings", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            AudioStore store, AudioConverter converter, VoiceUploadLimit uploads, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            // Lo stesso tetto delle voci: conta ogni tentativo, prima di leggere il file.
            if (!uploads.Try(user!.Id)) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            var (form, bad) = await VoiceEndpoints.ReadVoiceForm(ctx, ct);
            if (bad is not null) return bad;

            var now = clock.GetUtcNow();
            var (detail, unit, draft, refused) = await Prepare(db, form!, user!, now, ct);
            if (refused is not null) return refused;

            void Also(Proposal proposal)
            {
                if (unit is not null) db.Units.Add(unit);
                db.Sayings.Add(detail!.For(proposal.Id));
            }

            if (form!.Files.GetFile("audio") is not null)
                return await VoiceEndpoints.SaveWithVoice(form, user!, _ => Task.FromResult<(TranslateEndpoints.Draft?, IResult?)>((draft, null)),
                    Also, db, clock, store, converter, ct);

            var saved = TranslateEndpoints.NewProposal(db, draft!, user!.Id, now);
            Also(saved);
            await db.SaveChangesAsync(ct);
            return Results.Json(new { id = saved.Id, warnings = draft!.Warnings }, statusCode: 201);
        }).LimitBody(BodyLimits.Voice).CountSubmission("detti").OnePerUser();

        // L'elenco e le situazioni delle frasi di tutti i giorni valgono per tutte le lingue: le scrive solo l'amministratore (un curatore ne spegnerebbe per tutti).
        app.MapPost("/v1/phrases/daily", async (PhraseRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IMemoryCache cache, CancellationToken ct) =>
        {
            var (user, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var italian = TextRules.Normalize(req.Italian?.Trim() ?? "");
            var situation = TextRules.Normalize(req.Situation?.Trim() ?? "");
            if (!Fits(italian, TextRules.MaxPhraseLength) || !Fits(situation, SituationMax)) return Results.Json(new { error = "invalid_text" }, statusCode: 422);

            var unit = await db.Units.SingleOrDefaultAsync(u => u.ProjectId == PhraseProjects.DailyId && u.Text == italian && u.Context == "", ct);
            if (unit is { Active: true }) return Results.Json(new { error = "duplicate_phrase" }, statusCode: 409);
            if (unit is null) db.Units.Add(unit = new Unit { Id = Guid.NewGuid(), ProjectId = PhraseProjects.DailyId, Text = italian });
            unit.Active = true;
            unit.Section = situation;
            db.Record(clock.GetUtcNow(), user!.Id, StaffActionKinds.PhraseAdded, detail: $"{situation}: «{italian}»");
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Json(new { error = "duplicate_phrase" }, statusCode: 409); }
            PublicEndpoints.Forget(cache, clock.GetUtcNow());
            return Results.Json(new { id = unit.Id }, statusCode: 201);
        });

        // Togliere una frase italiana: stesse regole delle parole (UnitRemoval).
        app.MapPost("/v1/phrases/daily/{id:guid}/remove", (Guid id, UnitRemoval.Request req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
                AudioStore store, IMemoryCache cache, CancellationToken ct) =>
            UnitRemoval.RemoveAsync(id, [PhraseProjects.DailyId], req, ctx, auth, db, clock, store, cache, ct)).LimitRemovals();

        // I permessi scritti, uno per libro: li registra l'amministratore. Accanto, i libri per cui qualcuno aspetta.
        app.MapGet("/v1/admin/book-permissions", async (HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var items = await db.BookPermissions.AsNoTracking().OrderBy(b => b.Title).ThenBy(b => b.Author).ToListAsync(ct);
            var names = await AdminEndpoints.Names(db, items.Select(b => b.RegisteredById), ct);
            var asked = await (from d in db.Sayings.AsNoTracking()
                               join p in db.Proposals on d.ProposalId equals p.Id
                               where p.Status == ProposalStatus.Pending && d.Copy == SayingDetail.Permission
                               select new { d.BookTitle, d.BookAuthor }).ToListAsync(ct);
            var have = items.Select(b => b.Key).ToHashSet();
            return Results.Ok(new
            {
                items = items.Select(b => new { id = b.Id, title = b.Title, author = b.Author, note = b.Note, at = b.RegisteredAt, by = names.GetValueOrDefault(b.RegisteredById) }),
                waiting = asked.GroupBy(a => BookKey(a.BookTitle, a.BookAuthor)).Where(g => !have.Contains(g.Key))
                    .Select(g => new { title = g.First().BookTitle, author = g.First().BookAuthor ?? "", count = g.Count() }),
            });
        });

        app.MapPost("/v1/admin/book-permissions", async (PermissionRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (me, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var title = (req.Title ?? "").Trim();
            var author = (req.Author ?? "").Trim();
            var note = (req.Note ?? "").Trim();
            if (title.Length is 0 or > 200 || author.Length > 200 || note.Length is 0 or > 500
                || TextRules.HasHidden(title, TextRules.EmojiJoiner) || TextRules.HasHidden(author, TextRules.EmojiJoiner) || TextRules.HasHidden(note, TextRules.EmojiJoiner)) return Results.Json(new { error = "invalid_permission" }, statusCode: 422);
            var key = BookKey(title, author);
            if (await db.BookPermissions.AnyAsync(b => b.Key == key, ct)) return Results.Json(new { error = "already_registered" }, statusCode: 409);
            var now = clock.GetUtcNow();
            var permission = new BookPermission { Id = Guid.NewGuid(), Title = title, Author = author, Key = key, Note = note, RegisteredById = me!.Id, RegisteredAt = now };
            db.BookPermissions.Add(permission);
            db.Record(now, me.Id, StaffActionKinds.PermissionAdded, detail: $"«{title}» {author}".Trim(), reason: note);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.Json(new { error = "already_registered" }, statusCode: 409); }
            return Results.Json(new { id = permission.Id }, statusCode: 201);
        });

        // Tolto il permesso, ciò che è già pubblicato resta: si rimuove una voce alla volta, con il motivo.
        app.MapPost("/v1/admin/book-permissions/{id:guid}/remove", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (me, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var permission = await db.BookPermissions.SingleOrDefaultAsync(b => b.Id == id, ct);
            if (permission is null) return Results.NotFound(new { error = "not_found" });
            db.BookPermissions.Remove(permission);
            db.Record(clock.GetUtcNow(), me!.Id, StaffActionKinds.PermissionRemoved, detail: $"«{permission.Title}» {permission.Author}".Trim());
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    /// <summary>Titolo e autore senza accenti, maiuscole, spazi e punteggiatura: lo stesso libro scritto un po' diverso resta lo stesso libro.</summary>
    internal static string BookKey(string? title, string? author)
    {
        static string Plain(string? s) => new(PublicEndpoints.Fold(s ?? "").Where(char.IsLetterOrDigit).ToArray());
        return Plain(title) + "|" + Plain(author);
    }

    internal static bool Fits(string text, int max) => text.Length > 0 && text.Length <= max && !text.Any(c => c is '<' or '>' || (char.IsControl(c) && c != '\n')) && !TextRules.HasHidden(text, TextRules.EmojiJoiner);

    /// <summary>Il modulo di un modo di dire: controlla tutto, compresa la fonte, e prepara l'unità (nuova, o quella di «come si dice da te»).</summary>
    private static async Task<(SayingDetail?, Unit?, TranslateEndpoints.Draft?, IResult?)> Prepare(
        LimbasDb db, IFormCollection form, User user, DateTimeOffset now, CancellationToken ct)
    {
        static (SayingDetail?, Unit?, TranslateEndpoints.Draft?, IResult?) No(IResult why) => (null, null, null, why);
        static IResult Bad(params string[] errors) => Results.Json(new { error = "invalid_text", errors }, statusCode: 422);
        string Field(string name) => form[name].ToString().Replace("\r\n", "\n").Trim();
        string? Optional(string name) => Field(name) is { Length: > 0 } v ? v : null;

        var language = Field("language");
        var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == language, ct);
        var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == PhraseProjects.SayingsId, ct);
        if (lang is null || !lang.ListedIn(project)) return No(Results.NotFound(new { error = "not_found" }));
        if (!lang.OpenIn(project)) return No(Results.Json(new { error = "language_closed" }, statusCode: 403));
        if (await db.Proposals.CountAsync(p => p.AuthorId == user.Id && p.CreatedAt > now.AddHours(-1), ct) >= TranslateEndpoints.MaxProposalsPerHour)
            return No(Results.Json(new { error = "too_many_requests" }, statusCode: 429));

        var kind = Field("kind");
        if (kind is not (SayingDetail.Proverb or SayingDetail.Idiom)) return No(Bad("kind"));
        var place = Comuni.Find(Field("comune"))?.Name;
        if (place is null) return No(Bad("comune"));
        if (PlaceLanguage.Mismatch(place, lang.Code) is { } mismatch) return No(mismatch);
        var check = TextRules.CheckPhrase("", Field("text"));
        if (!check.Ok) return No(Bad([.. check.Errors]));
        var meaning = TextRules.Normalize(Field("meaning"));
        if (!Fits(meaning, MeaningMax)) return No(Bad("meaning"));
        var literal = Optional("literal");
        if (literal is not null && !Fits(literal, LiteralMax)) return No(Bad("literal"));

        var detail = new SayingDetail { Kind = kind, Meaning = meaning, Literal = literal, Source = Field("source") };
        if (detail.Source is not (SayingDetail.Heard or SayingDetail.Book)) return No(Bad("source"));
        if (detail.Source == SayingDetail.Book)
        {
            detail.BookTitle = Optional("title");
            detail.BookAuthor = Optional("author");
            detail.BookYear = Optional("year");
            detail.BookPage = Optional("page");
            detail.Copy = Field("copy");
            // Ciò che è stampato si copia solo se si sa di poterlo fare.
            if (detail.Copy is not (SayingDetail.Free or SayingDetail.Permission)) return No(Results.Json(new { error = "copy_blocked" }, statusCode: 422));
            if (new[] { detail.BookAuthor, detail.BookYear, detail.BookPage }.Any(v => v is not null && TextRules.HasHidden(v))) return No(Bad("book"));
            if (detail.BookTitle is null || !Fits(detail.BookTitle, 200) || detail.BookAuthor is { Length: > 200 }
                || detail.BookYear is { Length: > 20 } || detail.BookPage is { Length: > 20 }) return No(Bad("book"));
        }

        var lower = check.Normalized.ToLower();
        if (await db.Proposals.AnyAsync(p => p.AuthorId == user.Id && p.Status == ProposalStatus.Pending && p.LanguageCode == lang.Code
                && p.Place == place && p.Text.ToLower() == lower && db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == project.Id), ct))
            return No(Results.Json(new { error = "already_proposed" }, statusCode: 409));

        // Mandato dalla pagina di un altro: è il suggerimento «lo stesso, altrove», che conferma il curatore.
        Guid? same = null;
        if (Guid.TryParse(Field("sameAs"), out var other))
            same = await db.Proposals.Where(p => p.Id == other && p.Status == ProposalStatus.Approved
                && db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == project.Id && u.Active)).Select(p => (Guid?)p.UnitId).SingleOrDefaultAsync(ct);
        var unit = same is null ? NewUnit(meaning, kind) : null;
        return (detail, unit, new TranslateEndpoints.Draft(same ?? unit!.Id, lang.Code, true, check.Normalized, place, check.Warnings), null);
    }

    /// <summary>L'unità di un modo di dire: il contesto (il suo id) serve solo a non scontrarsi con un significato uguale.</summary>
    internal static Unit NewUnit(string meaning, string kind)
    {
        var id = Guid.NewGuid();
        return new Unit { Id = id, ProjectId = PhraseProjects.SayingsId, Text = meaning, Context = id.ToString("N"), Section = kind };
    }

    private static async Task<(User?, IResult?)> Staff(HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct)
    {
        var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
        if (error is not null) return (null, error);
        if (!user!.IsAdmin && !await db.Curators.AnyAsync(c => c.UserId == user.Id, ct)) return (null, Results.Json(new { error = "not_a_curator" }, statusCode: 403));
        return (user, null);
    }

    private static Source SourceOf(SayingDetail d, string? place) => new(d.Source, place, d.BookTitle, d.BookAuthor, d.BookPage);

    internal static Task<Everything> All(LimbasDb db, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        PublicEndpoints.Cached(cache, config, CacheKey, () => Load(db, VoiceEndpoints.Published(config), ct));

    private static async Task<Everything> Load(LimbasDb db, bool publishVoices, CancellationToken ct)
    {
        var units = await db.Units.AsNoTracking()
            .Where(u => u.Active && (u.ProjectId == PhraseProjects.SayingsId || u.ProjectId == PhraseProjects.DailyId))
            .Select(u => new { u.Id, u.ProjectId, u.Text, u.Section }).ToListAsync(ct);
        var ids = units.Select(u => u.Id).ToList();
        var rows = await (from p in db.Proposals.AsNoTracking()
                          join l in db.Languages on p.LanguageCode equals l.Code
                          where ids.Contains(p.UnitId) && p.Status == ProposalStatus.Approved
                          orderby p.DecidedAt, p.Id
                          select new { p.Id, p.UnitId, p.Text, p.Place, p.DecidedAt, l.Code, l.Name, p.License, p.Source, p.SourceUrl, p.CuratorId }).ToListAsync(ct);
        var rowIds = rows.Select(r => r.Id).ToList();
        var details = await db.Sayings.AsNoTracking().Where(d => rowIds.Contains(d.ProposalId)).ToDictionaryAsync(d => d.ProposalId, ct);
        var voices = (!publishVoices ? [] : await db.Recordings.AsNoTracking()
                .Where(r => rowIds.Contains(r.ProposalId) && r.Status == RecordingStatus.Approved)
                .OrderBy(r => r.DecidedAt).ThenBy(r => r.Place).Select(r => new { r.ProposalId, r.Id, r.Place }).ToListAsync(ct))
            .ToLookup(r => r.ProposalId, r => new PublicEndpoints.Voice(r.Id, r.Place));
        var credits = rows.ToDictionary(r => r.Id, r => Credit.Of(r.License, r.Source, r.SourceUrl, r.CuratorId));
        PublicEndpoints.Form Form(Guid id, string text, string code, string name, string? place) => new(text, code, name, place, id, voices[id].ToList(), credits[id]);

        var saying = units.Where(u => u.ProjectId == PhraseProjects.SayingsId).Select(u => u.Id).ToHashSet();
        var sayings = rows.Where(r => saying.Contains(r.UnitId) && details.ContainsKey(r.Id))
            .GroupBy(r => (r.UnitId, r.Code, Text: r.Text.ToLowerInvariant()))
            .Select(g =>
            {
                var first = g.First();
                var d = details[first.Id];
                return new Saying(first.Id, first.UnitId, d.Kind, first.Text, first.Code, first.Name, d.Meaning, d.Literal,
                    g.Select(r => details[r.Id].Usage).FirstOrDefault(x => x != null), g.Max(r => r.DecidedAt)!.Value,
                    g.Select(r => Form(r.Id, r.Text, r.Code, r.Name, r.Place)).ToList(),
                    g.Select(r => SourceOf(details[r.Id], r.Place)).ToList());
            })
            .OrderByDescending(s => s.ApprovedAt).ThenBy(s => s.Id).ToList();

        var byUnit = rows.ToLookup(r => r.UnitId);
        var daily = units.Where(u => u.ProjectId == PhraseProjects.DailyId)
            .OrderBy(u => u.Section, StringComparer.OrdinalIgnoreCase).ThenBy(u => u.Text, StringComparer.OrdinalIgnoreCase)
            .Select(u => new Phrase(u.Id, u.Text, u.Section ?? "",
                byUnit[u.Id].OrderBy(r => r.Code, StringComparer.Ordinal).Select(r => Form(r.Id, r.Text, r.Code, r.Name, r.Place)).ToList()))
            .ToList();
        return new Everything(sayings, daily);
    }

    /// <summary>Per la ricerca della home: i modi di dire che contengono le parole cercate, nel testo o nel significato.</summary>
    internal static async Task<List<Found>> SearchSayings(LimbasDb db, IMemoryCache cache, IConfiguration config, string folded, CancellationToken ct)
    {
        var all = await All(db, cache, config, ct);
        return all.Sayings
            .Where((_, i) => all.Folded[i].Text.Contains(folded, StringComparison.Ordinal) || all.Folded[i].Meaning.Contains(folded, StringComparison.Ordinal))
            .Take(PublicEndpoints.SearchMax)
            .Select(s => new Found(s.Id, s.Kind, s.Text, s.Meaning, s.Language, s.LanguageName, s.Forms[0].Place, s.Forms.Any(f => f.Voices.Count > 0), s.Forms.Select(f => f.Credit).FirstOrDefault(c => c != null)))
            .ToList();
    }
}
