// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Il resto della revisione (R2): riepilogo, elenco, storia di una forma, correzione dopo l'approvazione, motivi pronti.</summary>
public static partial class ReviewEndpoints
{
    public const int ListPage = 20;
    private const int MaxReasons = 8;
    private const int ReasonLabelMax = 40;
    private const int ReasonTextMax = 500;

    private const string MovedPrefix = "spostata:";

    public record CorrectRequest(string? Text);
    public record MoveRequest(Guid? UnitId);
    public record Meaning(Guid id, string context, string? example);
    public record ReasonItem(string? Label, string? Text);
    public record ReasonsRequest(string? Language, List<ReasonItem>? Items);
    public record ApprovedForm(string text, string? place, bool fromSource);

    public static void MapReviewMore(this IEndpointRouteBuilder app)
    {
        // Le lingue del curatore, con quante proposte aspettano e da quando.
        app.MapGet("/v1/review/summary", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var mine = await db.Curators.Where(c => c.UserId == user.Id).Select(c => c.LanguageCode).ToListAsync(ct);
            var waiting = await db.Proposals.AsNoTracking()
                .Where(p => mine.Contains(p.LanguageCode) && p.Status == ProposalStatus.Pending && db.Units.Any(u => u.Id == p.UnitId && u.Active))
                .GroupBy(p => p.LanguageCode).Select(g => new { g.Key, Count = g.Count(), Oldest = g.Min(p => p.CreatedAt) }).ToListAsync(ct);
            var since = clock.GetUtcNow().AddHours(-24);
            var decided = await db.ProposalEvents.CountAsync(e => e.ActorId == user.Id
                && (e.ToStatus == ProposalStatus.Approved || e.ToStatus == ProposalStatus.Rejected) && e.At > since
                && (e.Reason == null || !e.Reason.StartsWith(MovedPrefix)), ct);
            return Results.Ok(new
            {
                decidedToday = decided,
                languages = mine.Select(code =>
                {
                    var w = waiting.FirstOrDefault(x => x.Key == code);
                    return new { code, pending = w?.Count ?? 0, oldest = w?.Oldest };
                }),
            });
        });

        // L'elenco per lingua, progetto e stato. `author` = «me» o l'id di chi ha scelto di mostrare il nome.
        app.MapGet("/v1/review/list", async (string language, string? status, string? project, string? place, string? author, string? order, string? q, int? skip, int? take,
            HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (user, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;

            var wanted = status switch
            {
                "approved" => ProposalStatus.Approved,
                "rejected" => ProposalStatus.Rejected,
                "withdrawn" => ProposalStatus.Withdrawn,
                _ => ProposalStatus.Pending,
            };
            var search = (q ?? "").Trim();
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

            var scope = db.Proposals.AsNoTracking().Where(p => p.LanguageCode == language && db.Units.Any(u => u.Id == p.UnitId && u.Active));
            var filtered = scope.Where(p =>
                (project == null || db.Units.Any(u => u.Id == p.UnitId && db.Projects.Any(pr => pr.Id == u.ProjectId && pr.Slug == project)))
                && (place == null || p.Place == place)
                && (search.Length < 3 || EF.Functions.ILike(p.Text, pattern) || db.Units.Any(u => u.Id == p.UnitId && EF.Functions.ILike(u.Text, pattern))));
            if (author == "me") filtered = filtered.Where(p => p.AuthorId == user!.Id);
            else if (Guid.TryParse(author, out var who))
                // Chi non mostra il nome non si può isolare: sarebbe un modo per riconoscerlo.
                filtered = filtered.Where(p => p.AuthorId == who && !p.AuthorNameHidden && db.Users.Any(u => u.Id == who && u.ShowName && u.Nickname != null));

            var counts = await filtered.GroupBy(p => p.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
            int Count(ProposalStatus s) => counts.FirstOrDefault(c => c.Key == s)?.N ?? 0;

            var matching = filtered.Where(p => p.Status == wanted);
            var newest = order == "newest";
            var sorted = wanted == ProposalStatus.Pending || wanted == ProposalStatus.Withdrawn
                ? (newest ? matching.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id) : matching.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id))
                : (newest ? matching.OrderByDescending(p => p.DecidedAt ?? p.CreatedAt).ThenBy(p => p.Id) : matching.OrderBy(p => p.DecidedAt ?? p.CreatedAt).ThenBy(p => p.Id));
            var page = await sorted.Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? ListPage, 1, 100)).ToListAsync(ct);

            var unitIds = page.Select(p => p.UnitId).Distinct().ToList();
            var units = await (from u in db.Units.AsNoTracking()
                               join pr in db.Projects on u.ProjectId equals pr.Id
                               where unitIds.Contains(u.Id)
                               select new { u.Id, u.Text, u.Context, u.Section, pr.Slug, pr.AllowsVariants }).ToDictionaryAsync(u => u.Id, ct);
            var authorIds = scope.Where(p => p.AuthorId != null && !p.AuthorNameHidden).Select(p => p.AuthorId!.Value).Distinct();
            var shown = await db.Users.AsNoTracking().Where(u => authorIds.Contains(u.Id) && u.ShowName && u.Nickname != null && u.Id != user!.Id)
                .OrderBy(u => u.Nickname).Select(u => new { id = u.Id, name = u.Nickname }).ToListAsync(ct);
            var pageAuthors = page.Where(p => p.AuthorId != null).Select(p => p.AuthorId!.Value).Distinct().ToList();
            var people = await db.Users.AsNoTracking().Where(u => pageAuthors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
            var places = await scope.Where(p => p.Place != null).Select(p => p.Place!).Distinct().OrderBy(x => x).ToListAsync(ct);
            var shared = await db.AnotherCuratorAsync(user!.Id, language, ct);

            return Results.Ok(new
            {
                counts = new
                {
                    pending = Count(ProposalStatus.Pending), approved = Count(ProposalStatus.Approved),
                    rejected = Count(ProposalStatus.Rejected), withdrawn = Count(ProposalStatus.Withdrawn),
                },
                total = Count(wanted),
                places,
                authors = shown,
                items = page.Select(p =>
                {
                    var u = units[p.UnitId];
                    var a = p.AuthorId is { } id && people.TryGetValue(id, out var found) ? found : null;
                    var own = p.AuthorId == user.Id;
                    return new
                    {
                        id = p.Id, text = p.Text, place = p.Place, createdAt = p.CreatedAt, decidedAt = p.DecidedAt,
                        unitText = u.Text, context = u.Context, section = u.Section, project = u.Slug, allowsVariants = u.AllowsVariants,
                        fromImport = p.Origin == ProposalOrigin.Import,
                        // «Fonte scritta» solo ciò che è entrato già approvato: le frasi dell'app in attesa (o decise) sono dell'app.
                        fromSource = p.Origin == ProposalOrigin.Import && p.CuratorId == null && p.Status == ProposalStatus.Approved,
                        author = own ? user.Nickname : p.AuthorNameHidden ? "una persona" : Display(a),
                        own,
                        blocked = own && shared && p.Status == ProposalStatus.Pending,
                        suspended = a?.IsSuspended == true,
                    };
                }),
            });
        });

        // La storia di una forma: tutte le proposte della stessa grafia per quel significato, e quelle legate da una correzione.
        app.MapGet("/v1/proposals/{id:guid}/history", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (user, error, target) = await Decide(id, ctx, auth, db, ct, requirePending: false, notOwn: false);
            if (error is not null) return error;
            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == target!.UnitId, ct);
            var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == unit.ProjectId, ct);

            var sameUnit = await db.Proposals.AsNoTracking().Where(p => p.UnitId == unit.Id && p.LanguageCode == target!.LanguageCode).ToListAsync(ct);
            var related = sameUnit.Where(p => string.Equals(p.Text, target!.Text, StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).ToHashSet();
            related.Add(target!.Id);
            // Le correzioni legano grafie diverse: si seguono in avanti e all'indietro.
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var p in sameUnit.Where(p => p.OriginalProposalId is not null))
                {
                    var origin = p.OriginalProposalId!.Value;
                    if (related.Contains(p.Id) && related.Add(origin)) grew = true;
                    if (related.Contains(origin) && related.Add(p.Id)) grew = true;
                }
            }
            var byId = sameUnit.Where(p => related.Contains(p.Id)).ToDictionary(p => p.Id);
            var events = await db.ProposalEvents.AsNoTracking().Where(e => related.Contains(e.ProposalId)).OrderBy(e => e.At).ToListAsync(ct);
            var ids = events.Where(e => e.ActorId != null).Select(e => e.ActorId!.Value)
                .Concat(byId.Values.Where(p => p.AuthorId != null).Select(p => p.AuthorId!.Value)).Distinct().ToList();
            var people = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

            var contexts = await db.Units.AsNoTracking().Where(u => u.ProjectId == unit.ProjectId && u.Text == unit.Text).ToDictionaryAsync(u => u.Id, u => u.Context, ct);
            var lines = new List<object>();
            foreach (var e in events)
            {
                if (!byId.TryGetValue(e.ProposalId, out var p)) continue;
                var reason = e.Reason ?? "";
                string what;
                string? from = null;
                if (reason.StartsWith(MovedPrefix, StringComparison.Ordinal))
                {
                    what = "moved";
                    if (Guid.TryParse(reason[MovedPrefix.Length..], out var origin)) contexts.TryGetValue(origin, out from);
                }
                else if (reason == "annullata") what = e.ToStatus == ProposalStatus.Withdrawn ? "correction_undone" : "undone";
                else if (e.ToStatus == ProposalStatus.Pending) what = p.Origin == ProposalOrigin.Import ? "in_app" : "proposed";
                else if (e.ToStatus == ProposalStatus.Approved && p.Origin == ProposalOrigin.Import && e.ActorId is null) what = "imported";
                else if (e.ToStatus == ProposalStatus.Approved) what = reason.StartsWith("correzione:", StringComparison.Ordinal) ? "corrected" : "approved";
                else if (e.ToStatus == ProposalStatus.Rejected) what = "rejected";
                else if (e.ToStatus == ProposalStatus.Withdrawn) what = "withdrawn";
                else what = "superseded";
                // La riga «messa da parte» dall'originale di una correzione non dice niente di più.
                if (what == "superseded" && reason.StartsWith("scelta:", StringComparison.Ordinal)
                    && Guid.TryParse(reason["scelta:".Length..], out var winner) && byId.ContainsKey(winner)) continue;

                // Chi propone (o ritira) compare con il soprannome solo se l'ha scelto; chi decide è un curatore, e qui legge solo lo staff.
                var byAuthor = what is "proposed" or "in_app" or "withdrawn" or "imported";
                var actor = e.ActorId is { } a && people.TryGetValue(a, out var au) ? au : null;
                var name = what switch
                {
                    "imported" => "fonte scritta",
                    "in_app" => "l'app",
                    _ when byAuthor => p.AuthorNameHidden ? "una persona" : Display(actor),
                    _ => actor?.Nickname ?? "una persona cancellata",
                };
                lines.Add(new
                {
                    at = e.At, what, who = name, curator = !byAuthor, text = p.Text, place = p.Place,
                    reason = what == "rejected" ? reason : null,
                    self = reason == "autoapprovazione",
                    from,
                });
            }

            var approved = await ApprovedForms(db, unit.Id, target.LanguageCode, ct);
            var live = byId.Values.Where(p => p.Status == ProposalStatus.Approved).OrderByDescending(p => p.DecidedAt).FirstOrDefault();
            var shared = await db.AnotherCuratorAsync(user!.Id, target.LanguageCode, ct);
            var rootAuthor = live is null ? null : live.OriginalProposalId is { } r && byId.TryGetValue(r, out var root) ? root.AuthorId : live.AuthorId;
            return Results.Ok(new
            {
                language = target.LanguageCode,
                text = live?.Text ?? target.Text,
                unit = new
                {
                    id = unit.Id, text = unit.Text, context = unit.Context, section = unit.Section, project = project.Slug, allowsVariants = project.AllowsVariants,
                    example = project.AllowsVariants ? Examples.Find(unit.Text, unit.Context) : null,
                    meanings = project.AllowsVariants ? await OtherMeanings(db, unit, ct) : [],
                },
                approved,
                approvedId = live?.Id,
                fromSource = events.Any(e => e.ActorId == null && e.ToStatus == ProposalStatus.Approved && byId.TryGetValue(e.ProposalId, out var i) && i.Origin == ProposalOrigin.Import),
                canCorrect = live is not null && unit.Active && !(shared && rootAuthor == user.Id),
                // Si sposta ciò che è vivo: la forma approvata o, se non c'è, la proposta in attesa.
                movableId = live?.Id ?? byId.Values.Where(p => p.Status == ProposalStatus.Pending).Select(p => (Guid?)p.Id).FirstOrDefault(),
                events = lines,
            });
        });

        // Correggere la grafia di una forma già approvata: la vecchia resta nella storia, la nuova prende il suo posto.
        app.MapPost("/v1/proposals/{id:guid}/correct", async (Guid id, CorrectRequest req, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct, requirePending: false, notOwn: false);
            if (error is not null) return error;
            if (proposal!.Status != ProposalStatus.Approved) return Results.Json(new { error = "not_approved" }, statusCode: 409);
            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == proposal.UnitId, ct);
            var check = TextRules.For(proposal.IsVariant, unit.Text, req.Text ?? "");
            if (!check.Ok) return Results.Json(new { error = "invalid_text", errors = check.Errors }, statusCode: 422);
            if (check.Normalized == proposal.Text) return Results.Json(new { error = "unchanged" }, statusCode: 409);
            var now = clock.GetUtcNow();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await LockUnit(db, proposal.UnitId, proposal.LanguageCode, ct);
            var rows = (await db.Proposals.Where(p => p.UnitId == proposal.UnitId && p.LanguageCode == proposal.LanguageCode && p.Status == ProposalStatus.Approved).ToListAsync(ct))
                .Where(p => string.Equals(p.Text, proposal.Text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rows.Count == 0) return Results.Json(new { error = "not_approved" }, statusCode: 409);

            var originIds = rows.Where(p => p.OriginalProposalId != null).Select(p => p.OriginalProposalId!.Value).ToList();
            var origins = await db.Proposals.AsNoTracking().Where(p => originIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            Proposal Root(Proposal p) => p.OriginalProposalId is { } o && origins.TryGetValue(o, out var found) ? found : p;
            if (rows.Any(p => Root(p).AuthorId == user!.Id) && await db.AnotherCuratorAsync(user!.Id, proposal.LanguageCode, ct))
                return Results.Json(new { error = "own_proposal" }, statusCode: 403);

            var lower = check.Normalized.ToLower();
            var rowIds = rows.Select(p => p.Id).ToList();
            var others = await db.Proposals.AsNoTracking().Where(p => p.UnitId == proposal.UnitId && p.LanguageCode == proposal.LanguageCode
                && p.Status == ProposalStatus.Approved && !rowIds.Contains(p.Id) && p.Text.ToLower() == lower).Select(p => p.Place).ToListAsync(ct);
            if (rows.Any(p => others.Any(o => string.Equals(o, p.Place, StringComparison.OrdinalIgnoreCase))))
                return Results.Json(new { error = "duplicate_variant" }, statusCode: 409);

            var replacements = rows.Select(old => new Proposal
            {
                Id = Guid.NewGuid(), UnitId = old.UnitId, LanguageCode = old.LanguageCode, Text = check.Normalized, AuthorId = user!.Id,
                Origin = ProposalOrigin.User, Status = ProposalStatus.Approved, CreatedAt = now, DecidedAt = old.DecidedAt, CuratorId = user.Id,
                OriginalProposalId = Root(old).Id, Place = old.Place, IsVariant = old.IsVariant,
                // Chi corregge una forma importata non ne diventa l'autore.
                AuthorNameHidden = Root(old).Origin == ProposalOrigin.Import,
            }).ToList();

            for (var i = 0; i < rows.Count; i++)
            {
                db.ProposalEvents.Add(Event(rows[i].Id, ProposalStatus.Approved, ProposalStatus.Superseded, user!.Id, $"scelta:{replacements[i].Id}", now));
                rows[i].Status = ProposalStatus.Superseded;
            }
            await db.SaveChangesAsync(ct);       // prima si libera l'indice «una sola approvata»
            for (var i = 0; i < rows.Count; i++)
            {
                db.Proposals.Add(replacements[i]);
                db.ProposalEvents.Add(Event(replacements[i].Id, null, ProposalStatus.Approved, user!.Id, $"correzione:{rows[i].Id}", now));
            }
            db.Record(now, user!.Id, StaffActionKinds.FormCorrected, language: proposal.LanguageCode, proposal: replacements[0].Id,
                detail: $"«{Short(proposal.Text)}» → «{Short(check.Normalized)}»");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new { approvedId = replacements[0].Id });
        });

        // La proposta è finita sul significato sbagliato della stessa parola italiana («questo» pronome o determinante).
        // In attesa si sposta da sola; approvata si sposta con tutte le righe della stessa grafia. La storia la segue.
        app.MapPost("/v1/proposals/{id:guid}/move", async (Guid id, MoveRequest req, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct, requirePending: false, notOwn: false);
            if (error is not null) return error;
            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == proposal!.UnitId, ct);
            var target = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == req.UnitId, ct);
            if (!proposal!.IsVariant || target is null || !target.Active || target.Id == unit.Id || target.ProjectId != unit.ProjectId || target.Text != unit.Text)
                return Results.Json(new { error = "invalid_meaning" }, statusCode: 422);
            var language = proposal.LanguageCode;
            var now = clock.GetUtcNow();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Sempre nello stesso ordine, perché due spostamenti incrociati non si blocchino a vicenda.
            foreach (var unitId in new[] { unit.Id, target.Id }.Order()) await LockUnit(db, unitId, language, ct);
            var here = await db.Proposals.Where(p => p.UnitId == unit.Id && p.LanguageCode == language).ToListAsync(ct);
            var chosen = here.SingleOrDefault(p => p.Id == id);
            if (chosen is null || chosen.Status is not (ProposalStatus.Pending or ProposalStatus.Approved))
                return Results.Json(new { error = "not_movable" }, statusCode: 409);

            var moving = chosen.Status == ProposalStatus.Pending ? [chosen]
                : here.Where(p => p.Status == ProposalStatus.Approved && string.Equals(p.Text, chosen.Text, StringComparison.OrdinalIgnoreCase)).ToList();
            // Con le forme vive vanno le righe da cui vengono (gli originali delle correzioni).
            var ids = moving.Select(p => p.Id).ToHashSet();
            var linked = new List<Proposal>();
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var p in here.Where(p => !ids.Contains(p.Id) && p.Status is not (ProposalStatus.Pending or ProposalStatus.Approved)))
                {
                    if (!here.Any(m => ids.Contains(m.Id) && (m.OriginalProposalId == p.Id || p.OriginalProposalId == m.Id))) continue;
                    ids.Add(p.Id);
                    linked.Add(p);
                    grew = true;
                }
            }

            if (chosen.Status == ProposalStatus.Approved && await db.AnotherCuratorAsync(user!.Id, language, ct)
                && moving.Concat(linked.Where(p => moving.Any(m => m.OriginalProposalId == p.Id))).Any(p => p.AuthorId == user.Id && p.OriginalProposalId == null))
                return Results.Json(new { error = "own_proposal" }, statusCode: 403);

            var there = await db.Proposals.AsNoTracking().Where(p => p.UnitId == target.Id && p.LanguageCode == language
                && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved)).Select(p => new { p.Text, p.Place }).ToListAsync(ct);
            if (moving.Any(m => there.Any(t => string.Equals(t.Text, m.Text, StringComparison.OrdinalIgnoreCase) && string.Equals(t.Place, m.Place, StringComparison.OrdinalIgnoreCase))))
                return Results.Json(new { error = "duplicate_variant" }, statusCode: 409);

            foreach (var p in moving) db.ProposalEvents.Add(Event(p.Id, p.Status, p.Status, user!.Id, MovedPrefix + unit.Id, now));
            foreach (var p in moving.Concat(linked)) p.UnitId = target.Id;
            db.Record(now, user!.Id, StaffActionKinds.MeaningMoved, language: language, proposal: chosen.Id,
                detail: $"«{Short(chosen.Text)}» per «{Short(unit.Text)}»: da {unit.Context} a {target.Context}");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        app.MapGet("/v1/review/reasons", async (string language, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;
            var own = await db.RejectionReasons.AsNoTracking().Where(r => r.LanguageCode == language).OrderBy(r => r.Position)
                .Select(r => new { label = r.Label, text = r.Text }).ToListAsync(ct);
            if (own.Count > 0) return Results.Ok(new { custom = true, items = own });
            var name = await db.Languages.Where(l => l.Code == language).Select(l => l.Name).SingleAsync(ct);
            return Results.Ok(new { custom = false, items = DefaultReasons(name).Select(r => new { label = r.Label, text = r.Text }) });
        });

        // I curatori di una lingua scrivono i loro motivi; un elenco vuoto torna a quelli di partenza.
        app.MapPut("/v1/review/reasons", async (ReasonsRequest req, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var language = req.Language ?? "";
            var (_, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;
            var items = (req.Items ?? []).Select(i => (Label: (i.Label ?? "").Trim(), Text: (i.Text ?? "").Trim())).ToList();
            if (items.Count > MaxReasons || items.Any(i => i.Label.Length is 0 or > ReasonLabelMax || i.Text.Length is 0 or > ReasonTextMax))
                return Results.Json(new { error = "invalid_reasons" }, statusCode: 422);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.RejectionReasons.Where(r => r.LanguageCode == language).ExecuteDeleteAsync(ct);
            db.RejectionReasons.AddRange(items.Select((i, n) => new RejectionReason { Id = Guid.NewGuid(), LanguageCode = language, Label = i.Label, Text = i.Text, Position = n }));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
    }

    private static (string Label, string Text)[] DefaultReasons(string language)
    {
        var name = language.ToLowerInvariant();
        var of = "aeiou".Contains(name[0]) ? "dell'" : "del ";
        return
        [
            ("Dice un'altra cosa", "Dice un'altra cosa rispetto all'italiano."),
            ("Grafia", $"La grafia non segue le regole {of}{name}."),
            ("Non è la lingua giusta", "Sembra un'altra lingua, non quella richiesta."),
            ("Doppione", "C'è già la stessa forma nell'archivio."),
        ];
    }

    /// <summary>Gli altri significati della stessa parola italiana nello stesso progetto.</summary>
    private static async Task<List<Meaning>> OtherMeanings(LimbasDb db, Unit unit, CancellationToken ct) =>
        (await db.Units.AsNoTracking().Where(u => u.ProjectId == unit.ProjectId && u.Text == unit.Text && u.Id != unit.Id && u.Active)
            .OrderBy(u => u.Context).Select(u => new { u.Id, u.Context }).ToListAsync(ct))
        .Select(u => new Meaning(u.Id, u.Context, Examples.Find(unit.Text, u.Context))).ToList();

    private static string Short(string s) => s.Length <= 80 ? s : s[..79] + "…";

    /// <summary>Le forme approvate di un significato; «da una fonte scritta» se la forma (o ciò che ha corretto) è stata importata.</summary>
    private static async Task<List<ApprovedForm>> ApprovedForms(LimbasDb db, Guid unitId, string language, CancellationToken ct) =>
        (await db.Proposals.AsNoTracking().Where(p => p.UnitId == unitId && p.LanguageCode == language && p.Status == ProposalStatus.Approved)
            .OrderBy(p => p.DecidedAt).ThenBy(p => p.Text)
            .Select(p => new
            {
                p.Text, p.Place,
                Source = (p.Origin == ProposalOrigin.Import && p.CuratorId == null)
                    || db.Proposals.Any(o => o.Id == p.OriginalProposalId && o.Origin == ProposalOrigin.Import && o.CuratorId == null),
            }).ToListAsync(ct))
        .Select(p => new ApprovedForm(p.Text, p.Place, p.Source)).ToList();

    /// <summary>Una sola decisione alla volta per frase: chi arriva insieme va in fila, ritiri compresi.</summary>
    private static async Task LockUnit(LimbasDb db, Guid unitId, string language, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {unitId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.proposals WHERE \"UnitId\" = {unitId} AND \"LanguageCode\" = {language} FOR UPDATE", ct);
    }
}
