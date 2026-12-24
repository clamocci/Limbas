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
    private const string HandoverPrefix = "sostegno:";

    /// <summary>`VoiceSays`: se la forma ha delle voci, dicono proprio la grafia corretta?</summary>
    public record CorrectRequest(string? Text, bool? VoiceSays = null, Dictionary<string, string?>? Forms = null, string? Italian = null, string? Meaning = null);
    public record MoveRequest(Guid? UnitId);
    public record HistoryLine(DateTimeOffset at, string what, string who, bool curator, string text, string? place, string? reason, bool self,
        string? from, string? voice, string? voiceReason, string? report, IReadOnlyList<string>? people = null);
    public record Meaning(Guid id, string context, string? example);
    public record ReasonItem(string? Label, string? Text);
    public record ReasonsRequest(string? Language, List<ReasonItem>? Items);
    public record VoiceRef(Guid id, string place, double seconds);
    public record ApprovedForm(string text, string? place, bool fromSource, Guid id, IReadOnlyList<VoiceRef> voices, string? source, Credit? credit)
    {
        /// <summary>Le forme di una scheda del corso con più forme; vuoto per tutte le altre.</summary>
        public IReadOnlyList<object> Forms { get; init; } = [];
    }

    public static void MapReviewMore(this IEndpointRouteBuilder app)
    {
        // Le lingue del curatore, con quante proposte aspettano e da quando.
        // Il numero accanto a «Revisione»: proposte e contributi di Cultura in attesa, più le segnalazioni aperte.
        app.MapGet("/v1/review/count", async (HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var todo = await ReviewTodo.LoadAsync(db, user, ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new { total = todo.Total });
        });

        app.MapGet("/v1/review/summary", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, IConfiguration config, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var todo = await ReviewTodo.LoadAsync(db, user, ct);
            var mine = todo.Curated;
            // Chi amministra vede anche le lingue non sue che hanno segnalazioni aperte.
            var languages = mine.Concat(todo.Reports.Keys.Concat(todo.CultureReports.Keys).Where(code => !mine.Contains(code))).Distinct().ToList();
            var oldest = await ReviewTodo.Waiting(db, mine).GroupBy(p => p.LanguageCode).Select(g => new { g.Key, Oldest = g.Min(p => p.CreatedAt) }).ToListAsync(ct);
            // Le decisioni delle ultime 24 ore con la regola unica dei «Numeri»: le annullate e gli spostamenti non contano.
            var now = clock.GetUtcNow();
            var decided = await Limbas.Api.Numbers.StaffDecisions.CountLast24HoursAsync(db, user.Id, now, ct);
            // Quante delle attese sono di «Frasi e proverbi».
            var phrases = (await db.Proposals.AsNoTracking()
                    .Where(p => mine.Contains(p.LanguageCode) && p.Status == ProposalStatus.Pending && db.Units.Any(u => u.Id == p.UnitId && u.Active
                        && (u.ProjectId == PhraseProjects.SayingsId || u.ProjectId == PhraseProjects.DailyId)))
                    .GroupBy(p => p.LanguageCode).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
                .ToDictionary(g => g.Key, g => g.Count);
            return Results.Ok(new
            {
                decidedToday = decided,
                // Vero solo se i numeri per persona sono accesi e chi chiede è curatore: la Revisione mostra «I tuoi numeri» solo allora.
                numbersEnabled = mine.Count > 0 && NumbersEndpoints.ReviewerStatsEnabled(config),
                languages = languages.Select(code => new
                {
                    code, curator = mine.Contains(code), pending = todo.Pending.GetValueOrDefault(code), oldest = oldest.FirstOrDefault(x => x.Key == code)?.Oldest,
                    reports = todo.Reports.GetValueOrDefault(code), phrases = phrases.GetValueOrDefault(code),
                    culture = todo.Culture.GetValueOrDefault(code), cultureReports = todo.CultureReports.GetValueOrDefault(code),
                }),
            });
        });

        // L'elenco per lingua, progetto e stato. `author` = «me» o l'id di chi ha scelto di mostrare il nome.
        app.MapGet("/v1/review/list", async (string language, string? status, string? project, string? place, string? author, string? order, string? q, int? skip, int? take, string? voice,
            HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (user, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;

            var wanted = status switch
            {
                "approved" => ProposalStatus.Approved,
                "rejected" => ProposalStatus.Rejected,
                "withdrawn" => ProposalStatus.Withdrawn,
                "removed" => ProposalStatus.Removed,
                _ => ProposalStatus.Pending,
            };
            var reportedOnly = status == "reported";
            var search = (q ?? "").Trim();
            var pattern = "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

            var scope = db.Proposals.AsNoTracking().Where(p => p.LanguageCode == language && db.Units.Any(u => u.Id == p.UnitId && (u.Active || u.AddedByPeople)));
            var filtered = scope.Where(p =>
                (project == null || db.Units.Any(u => u.Id == p.UnitId && db.Projects.Any(pr => pr.Id == u.ProjectId && pr.Slug == project)))
                && (place == null || p.Place == place)
                && (search.Length < 3 || EF.Functions.ILike(p.Text, pattern) || db.Units.Any(u => u.Id == p.UnitId && EF.Functions.ILike(u.Text, pattern))));
            if (author == "me") filtered = filtered.Where(p => p.AuthorId == user!.Id);
            else if (Guid.TryParse(author, out var who))
                // Chi non mostra il nome non si può isolare: sarebbe un modo per riconoscerlo.
                filtered = filtered.Where(p => p.AuthorId == who && !p.AuthorNameHidden && db.Users.Any(u => u.Id == who && u.ShowName && u.Nickname != null));

            if (voice == "with") filtered = filtered.Where(p => db.Recordings.Any(r => r.ProposalId == p.Id || r.SubmittedProposalId == p.Id));
            else if (voice == "without") filtered = filtered.Where(p => !db.Recordings.Any(r => r.ProposalId == p.Id || r.SubmittedProposalId == p.Id));
            var withReports = filtered.Where(p => db.Reports.Any(r => r.ProposalId == p.Id && r.ClosedAt == null));

            var counts = await filtered.GroupBy(p => p.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
            int Count(ProposalStatus s) => counts.FirstOrDefault(c => c.Key == s)?.N ?? 0;

            var reportedCount = await withReports.CountAsync(ct);
            var matching = reportedOnly ? withReports : filtered.Where(p => p.Status == wanted);
            var newest = order == "newest";
            var sorted = wanted == ProposalStatus.Pending || wanted == ProposalStatus.Withdrawn
                ? (newest ? matching.OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id) : matching.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id))
                : (newest ? matching.OrderByDescending(p => p.DecidedAt ?? p.CreatedAt).ThenBy(p => p.Id) : matching.OrderBy(p => p.DecidedAt ?? p.CreatedAt).ThenBy(p => p.Id));
            var page = await sorted.Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? ListPage, 1, 100)).ToListAsync(ct);

            var unitIds = page.Select(p => p.UnitId).Distinct().ToList();
            var units = await (from u in db.Units.AsNoTracking()
                               join pr in db.Projects on u.ProjectId equals pr.Id
                               where unitIds.Contains(u.Id)
                               select new { u.Id, u.Text, u.Context, u.Section, pr.Slug, pr.AllowsVariants, Added = u.AddedByPeople }).ToDictionaryAsync(u => u.Id, ct);
            var authorIds = scope.Where(p => p.AuthorId != null && !p.AuthorNameHidden).Select(p => p.AuthorId!.Value).Distinct();
            var shown = await db.Users.AsNoTracking().Where(u => authorIds.Contains(u.Id) && u.ShowName && u.Nickname != null && u.Id != user!.Id)
                .OrderBy(u => u.Nickname).Select(u => new { id = u.Id, name = u.Nickname }).ToListAsync(ct);
            var pageAuthors = page.Where(p => p.AuthorId != null).Select(p => p.AuthorId!.Value).Distinct().ToList();
            var people = await db.Users.AsNoTracking().Where(u => pageAuthors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
            var places = await scope.Where(p => p.Place != null).Select(p => p.Place!).Distinct().OrderBy(x => x).ToListAsync(ct);
            var shared = await db.AnotherCuratorAsync(user!.Id, language, ct);
            var pageIds = page.Select(p => p.Id).ToList();
            var meant = await db.Sayings.AsNoTracking().Where(d => pageIds.Contains(d.ProposalId)).ToDictionaryAsync(d => d.ProposalId, d => d.Meaning, ct);
            var wordMeans = await WordMeanings(db, pageIds, ct);
            var recorded = await db.Recordings.AsNoTracking().Where(r => pageIds.Contains(r.ProposalId) || pageIds.Contains(r.SubmittedProposalId))
                .OrderByDescending(r => r.CreatedAt).ToListAsync(ct);
            // Le schede del corso con più forme: la scheda e le forme di ciascuna proposta.
            var cards = await CourseView.ByUnitsAsync(db, page.Where(p => units[p.UnitId].Slug == CourseProject.Slug).Select(p => p.UnitId), ct);
            var forms = await CourseView.FormsAsync(db, cards.Count == 0 ? [] : pageIds, ct);

            return Results.Ok(new
            {
                counts = new
                {
                    pending = Count(ProposalStatus.Pending), approved = Count(ProposalStatus.Approved),
                    rejected = Count(ProposalStatus.Rejected), withdrawn = Count(ProposalStatus.Withdrawn),
                    removed = Count(ProposalStatus.Removed), reported = reportedCount,
                },
                total = reportedOnly ? reportedCount : Count(wanted),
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
                        unitText = meant.GetValueOrDefault(p.Id, u.Text), means = wordMeans.GetValueOrDefault(p.Id), added = u.Added, context = PhraseProjects.Context(u.Slug, u.Context), section = u.Section, project = u.Slug, allowsVariants = u.AllowsVariants,
                        fromImport = p.Origin == ProposalOrigin.Import,
                        // «Fonte scritta» solo ciò che è entrato già approvato: le frasi dell'app in attesa (o decise) sono dell'app.
                        fromSource = p.Origin == ProposalOrigin.Import && p.CuratorId == null && p.Status == ProposalStatus.Approved,
                        wikimedia = p.License == FormLicenses.CcBySa,
                        author = own ? user.Nickname : p.AuthorNameHidden ? "una persona" : Display(a),
                        own,
                        blocked = own && shared && p.Status == ProposalStatus.Pending,
                        voiceSeconds = (recorded.FirstOrDefault(r => (r.ProposalId == p.Id || r.SubmittedProposalId == p.Id) && r.AuthorId == p.AuthorId) ?? recorded.FirstOrDefault(r => r.ProposalId == p.Id || r.SubmittedProposalId == p.Id)) is { } v ? v.DurationMs / 1000.0 : (double?)null,
                        suspended = a?.IsSuspended == true,
                        card = cards.TryGetValue(p.UnitId, out var card) ? CourseView.CardDto(card) : null,
                        forms = CourseView.FormsDto(cards.GetValueOrDefault(p.UnitId), forms.GetValueOrDefault(p.Id)),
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
            var recordings = await db.Recordings.AsNoTracking().Where(r => related.Contains(r.ProposalId) || related.Contains(r.SubmittedProposalId)).ToListAsync(ct);
            var reports = await db.Reports.AsNoTracking().Where(r => related.Contains(r.ProposalId)).OrderBy(r => r.CreatedAt).ToListAsync(ct);
            var backers = await db.Supports.AsNoTracking().Where(x => related.Contains(x.ProposalId) && x.CreatedAt != null).OrderBy(x => x.CreatedAt).ToListAsync(ct);
            var ids = backers.Select(x => x.UserId).Concat(events.Where(e => e.ActorId != null).Select(e => e.ActorId!.Value)
                .Concat(byId.Values.Where(p => p.AuthorId != null).Select(p => p.AuthorId!.Value))
                .Concat(recordings.Where(r => r.DecidedById != null).Select(r => r.DecidedById!.Value))
                .Concat(reports.Where(r => r.ClosedById != null).Select(r => r.ClosedById!.Value))).Distinct().ToList();
            var people = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

            var contexts = await db.Units.AsNoTracking().Where(u => u.ProjectId == unit.ProjectId && u.Text == unit.Text).ToDictionaryAsync(u => u.Id, u => u.Context, ct);
            var lines = new List<HistoryLine>();
            foreach (var e in events)
            {
                if (!byId.TryGetValue(e.ProposalId, out var p)) continue;
                var reason = e.Reason ?? "";
                string what;
                string? from = null;
                IReadOnlyList<string>? merged = null;
                // Le copie chiuse da un'unione non hanno una riga: ce n'è una sola, quella della scelta.
                if (e.ToStatus == ProposalStatus.Superseded && reason.StartsWith(MergePrefix, StringComparison.Ordinal)) continue;
                if (reason.StartsWith(MovedPrefix, StringComparison.Ordinal))
                {
                    what = "moved";
                    if (Guid.TryParse(reason[MovedPrefix.Length..], out var origin)) contexts.TryGetValue(origin, out from);
                }
                else if (reason.StartsWith(VoicePrefix, StringComparison.Ordinal)) what = "voice_added";
                else if (reason.StartsWith(JoinedPrefix, StringComparison.Ordinal)) what = "joined";
                else if (reason.StartsWith(CopyPrefix, StringComparison.Ordinal)) what = "copy_closed";
                else if (reason.StartsWith(HandoverPrefix, StringComparison.Ordinal)) what = "handed_over";
                else if (e.ToStatus == ProposalStatus.Removed) what = "removed";
                else if (reason == "annullata") what = e.ToStatus == ProposalStatus.Withdrawn ? "correction_undone" : "undone";
                else if (e.ToStatus == ProposalStatus.Pending) what = p.Origin == ProposalOrigin.Import ? "in_app" : "proposed";
                else if (e.ToStatus == ProposalStatus.Approved && p.Origin == ProposalOrigin.Import && e.ActorId is null) what = "imported";
                else if (e.ToStatus == ProposalStatus.Approved)
                {
                    var mergeReason = MergePrefix + p.Id;
                    var copies = events.Where(x => x.Reason == mergeReason && x.ToStatus == ProposalStatus.Superseded && byId.ContainsKey(x.ProposalId)).ToList();
                    what = copies.Count > 0 ? "merged" : reason.StartsWith("correzione:", StringComparison.Ordinal) ? "corrected" : "approved";
                    if (copies.Count > 0)
                        merged = copies.Select(x => byId[x.ProposalId]).Select(c => c.AuthorNameHidden ? "una persona" : Display(c.AuthorId is { } ca && people.TryGetValue(ca, out var cu) ? cu : null)).ToList();
                }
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
                    "handed_over" => Display(actor),
                    _ when byAuthor => p.AuthorNameHidden ? "una persona" : Display(actor),
                    _ => actor?.Nickname ?? "una persona cancellata",
                };
                // La voce arrivata con la proposta, e che cosa ne ha deciso chi ha deciso la forma.
                string? voiceOutcome = null, voiceReason = null;
                if (what == "proposed" && recordings.Any(r => r.SubmittedProposalId == p.Id && r.AuthorId == p.AuthorId)) voiceOutcome = "sent";
                else if (what is "approved" or "corrected" or "voice_added" or "rejected" or "merged")
                {
                    var decided = recordings.OrderByDescending(r => r.AuthorId == p.AuthorId).FirstOrDefault(r => (r.SubmittedProposalId == p.Id || r.SubmittedProposalId == p.OriginalProposalId)
                        && r.DecidedById == e.ActorId && (r.Status != RecordingStatus.Pending) && (r.DecidedAt == e.At || r.Status is RecordingStatus.Removed or RecordingStatus.Approved));
                    if (decided is not null)
                    {
                        voiceOutcome = decided.Status == RecordingStatus.Rejected ? "rejected" : "approved";
                        voiceReason = decided.Status == RecordingStatus.Rejected && what != "rejected" ? decided.Reason : null;
                    }
                }
                lines.Add(new HistoryLine(e.At, what, name, !byAuthor, p.Text, p.Place,
                    what is "rejected" or "removed" ? reason : what == "copy_closed" ? p.RejectionReason : null, reason == "autoapprovazione", from, voiceOutcome, voiceReason, null, merged));
            }
            foreach (var b in backers.Where(x => byId.ContainsKey(x.ProposalId)))
                lines.Add(new HistoryLine(b.CreatedAt!.Value, "supported", Display(people.GetValueOrDefault(b.UserId)), false, byId[b.ProposalId].Text, byId[b.ProposalId].Place, null, false, null, b.RecordingId != null ? "sent" : null, null, null));
            string Curator_(Guid? id) => id is { } c && people.TryGetValue(c, out var u) ? u.Nickname ?? "una persona cancellata" : "una persona cancellata";
            // Voci tolte e segnalazioni stanno nella stessa storia, in ordine di tempo.
            foreach (var rec in recordings.Where(x => x.Status == RecordingStatus.Removed && x.DecidedAt != null && byId.ContainsKey(x.ProposalId)))
                if (!lines.Any(l => l.what == "removed" && l.at == rec.DecidedAt))
                    lines.Add(new HistoryLine(rec.DecidedAt!.Value, "voice_removed", Curator_(rec.DecidedById), true, byId[rec.ProposalId].Text, rec.Place, rec.Reason, false, null, null, null, null));
            foreach (var rep in reports.Where(x => byId.ContainsKey(x.ProposalId)))
                lines.Add(new HistoryLine(rep.CreatedAt, "reported", "una persona", false, byId[rep.ProposalId].Text, byId[rep.ProposalId].Place, rep.Note, false, null, null, null, rep.Reason));
            foreach (var g in reports.Where(x => x.Outcome == "kept" && x.ClosedAt != null && byId.ContainsKey(x.ProposalId)).GroupBy(x => (x.ClosedAt, x.ProposalId)))
                lines.Add(new HistoryLine(g.Key.ClosedAt!.Value, "reports_closed", Curator_(g.First().ClosedById), true, byId[g.Key.ProposalId].Text, byId[g.Key.ProposalId].Place, null, false, null, null, null, null));
            lines = [.. lines.OrderBy(l => l.at)];

            var approved = await ApprovedForms(db, unit.Id, target.LanguageCode, ct);
            var card = project.Slug == CourseProject.Slug ? await CourseView.ByUnitAsync(db, unit.Id, ct) : null;
            if (card is { HasFields: true })
            {
                var written = await CourseView.FormsAsync(db, approved.Select(a => a.id), ct);
                approved = approved.Select(a => a with { Forms = CourseView.FormsDto(card, written.GetValueOrDefault(a.id)) }).ToList();
            }
            var live = byId.Values.Where(p => p.Status == ProposalStatus.Approved).OrderByDescending(p => p.DecidedAt).FirstOrDefault();
            var shared = await db.AnotherCuratorAsync(user!.Id, target.LanguageCode, ct);
            var rootAuthor = live is null ? null : live.OriginalProposalId is { } r && byId.TryGetValue(r, out var root) ? root.AuthorId : live.AuthorId;
            var isSaying = project.Slug == PhraseProjects.Sayings;
            var shownId = live?.Id ?? target.Id;
            var meaning = isSaying ? await db.Sayings.Where(d => d.ProposalId == shownId).Select(d => d.Meaning).SingleOrDefaultAsync(ct) : null;
            return Results.Ok(new
            {
                language = target.LanguageCode,
                text = live?.Text ?? target.Text,
                unit = new
                {
                    id = unit.Id, text = meaning ?? unit.Text, context = PhraseProjects.Context(project.Slug, unit.Context), section = unit.Section,
                    project = project.Slug, allowsVariants = project.AllowsVariants, added = unit.AddedByPeople, local = project.Slug == WordProjects.Local,
                    example = project.AllowsVariants ? Examples.Find(unit.Text, unit.Context) : null,
                    meanings = project.AllowsVariants && !isSaying ? await OtherMeanings(db, unit, ct) : [],
                },
                approved,
                card = card is null ? null : CourseView.CardDto(card),
                means = (await WordMeanings(db, [shownId], ct)).GetValueOrDefault(shownId),
                approvedId = live?.Id,
                source = approved.Where(f => byId.ContainsKey(f.id)).Select(f => f.source).FirstOrDefault(x => x != null),
                // L'attribuzione resta nella storia anche quando la forma importata è stata tolta o corretta.
                credit = byId.Values.Where(p => p.License != null).OrderByDescending(p => p.Status == ProposalStatus.Approved)
                    .Select(p => Credit.Of(p.License, p.Source, p.SourceUrl, p.CuratorId)).FirstOrDefault(),
                openReports = reports.Count(r => r.ClosedAt == null),
                fromSource = events.Any(e => e.ActorId == null && e.ToStatus == ProposalStatus.Approved && byId.TryGetValue(e.ProposalId, out var i) && i.Origin == ProposalOrigin.Import),
                canCorrect = live is not null && unit.Active && !(shared && rootAuthor == user.Id),
                // Si sposta ciò che è vivo: la forma approvata o, se non c'è, la proposta in attesa.
                movableId = live?.Id ?? byId.Values.Where(p => p.Status == ProposalStatus.Pending).Select(p => (Guid?)p.Id).FirstOrDefault(),
                events = lines,
            });
        });

        // Correggere la grafia di una forma già approvata: la vecchia resta nella storia, la nuova prende il suo posto.
        app.MapPost("/v1/proposals/{id:guid}/correct", async (Guid id, CorrectRequest req, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, Limbas.Infrastructure.Audio.AudioStore store, Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct, requirePending: false, notOwn: false);
            if (error is not null) return error;
            if (proposal!.Status != ProposalStatus.Approved) return Results.Json(new { error = "not_approved" }, statusCode: 409);
            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == proposal.UnitId, ct);
            var slug = (await TextAndProject(db, unit.Id, ct)).Slug;
            var card = slug == CourseProject.Slug ? await CourseView.ByUnitAsync(db, unit.Id, ct) : null;
            if (card is not { HasFields: true } && req.Forms is not null) return Results.Json(new { error = "no_fields" }, statusCode: 422);
            TextCheck check;
            Dictionary<string, string>? newForms = null;
            if (card is { HasFields: true })
            {
                // Una scheda con più forme si corregge per forme: il testo nuovo è il riassunto.
                if (!string.IsNullOrWhiteSpace(req.Text)) return Results.Json(new { error = "use_forms" }, statusCode: 422);
                var fc = CourseRules.Check(card.Card.Kind, unit.Text, card.Keys, req.Forms);
                if (!fc.Ok) return Results.Json(new { error = "invalid_forms", errors = fc.Errors }, statusCode: 422);
                var written = await db.ProposalForms.AsNoTracking().Where(f => f.ProposalId == proposal.Id).ToListAsync(ct);
                if (CourseRules.Same(fc.Forms, written.ToDictionary(f => f.Key, f => f.Text))) return Results.Json(new { error = "unchanged" }, statusCode: 409);
                newForms = fc.Forms;
                check = new TextCheck(fc.Summary, [], []);
            }
            else
            {
                check = CourseView.CheckText(slug, card?.Card.Kind ?? (slug == CourseProject.Slug ? await CourseView.KindOfUnitAsync(db, unit.Id, ct) : null), proposal.IsVariant, unit.Text, req.Text ?? "");
                if (!check.Ok) return Results.Json(new { error = "invalid_text", errors = check.Errors }, statusCode: 422);
                if (check.Normalized == proposal.Text && req.Italian is null && req.Meaning is null) return Results.Json(new { error = "unchanged" }, statusCode: 409);
            }
            var now = clock.GetUtcNow();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await LockUnit(db, proposal.UnitId, proposal.LanguageCode, ct);
            // Una parola aggiunta da una persona: anche la parola italiana e cosa vuol dire.
            string? wordMeaning = null;
            if (slug != PhraseProjects.Sayings && slug != CourseProject.Slug)
            {
                var unitRow = await db.Units.SingleAsync(u => u.Id == proposal.UnitId, ct);
                var (m, wordRefused) = await WordEdits(db, unitRow, slug, req.Italian, req.Meaning, user!, proposal.LanguageCode, ct);
                if (wordRefused is not null) return wordRefused;
                wordMeaning = m;
            }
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
                // Una correzione è un'opera derivata: la fonte e la licenza dell'originale la seguono.
                Source = Root(old).Source, SourceUrl = Root(old).SourceUrl, License = Root(old).License,
                // Chi corregge una forma importata non ne diventa l'autore.
                AuthorNameHidden = Root(old).Origin == ProposalOrigin.Import,
            }).ToList();

            // Le voci restano solo se il curatore conferma che dicono la grafia corretta.
            var oldIds = rows.Select(p => p.Id).ToList();
            var voices = await db.Recordings.Where(r => oldIds.Contains(r.ProposalId) && r.Status == RecordingStatus.Approved).ToListAsync(ct);
            if (voices.Count > 0 && req.VoiceSays is null) return Results.Json(new { error = "voice_decision_required" }, statusCode: 422);

            for (var i = 0; i < rows.Count; i++)
            {
                db.ProposalEvents.Add(Event(rows[i].Id, ProposalStatus.Approved, ProposalStatus.Superseded, user!.Id, $"scelta:{replacements[i].Id}", now));
                rows[i].Status = ProposalStatus.Superseded;
            }
            await db.SaveChangesAsync(ct);       // prima si libera l'indice «una sola approvata»
            for (var i = 0; i < rows.Count; i++)
            {
                db.Proposals.Add(replacements[i]);
                var oldId = rows[i].Id;
                if (await db.Sayings.AsNoTracking().SingleOrDefaultAsync(d => d.ProposalId == oldId, ct) is { } detail)
                    db.Sayings.Add(detail.For(replacements[i].Id));
                await CopyMeaning(db, oldId, replacements[i].Id, wordMeaning, ct);
                if (newForms is not null) db.ProposalForms.AddRange(newForms.Select(f => new ProposalForm { ProposalId = replacements[i].Id, Key = f.Key, Text = f.Value }));
                db.ProposalEvents.Add(Event(replacements[i].Id, null, ProposalStatus.Approved, user!.Id, $"correzione:{rows[i].Id}", now));
            }
            var files = new List<string?>();
            foreach (var v in voices)
            {
                if (req.VoiceSays == true) v.ProposalId = replacements[oldIds.IndexOf(v.ProposalId)].Id;
                else
                {
                    files.Add(v.FileName);
                    v.Status = RecordingStatus.Removed;
                    v.Reason = "Dice un'altra parola: la grafia è stata corretta.";
                    v.DecidedById = user!.Id;
                    v.DecidedAt = now;
                    v.FileName = null;
                }
            }
            // Le segnalazioni aperte seguono la forma nuova.
            for (var i = 0; i < rows.Count; i++)
            {
                var (was, became) = (rows[i].Id, replacements[i].Id);
                await db.SaveChangesAsync(ct);
                await db.Reports.Where(r => r.ProposalId == was && r.ClosedAt == null).ExecuteUpdateAsync(s => s.SetProperty(r => r.ProposalId, became), ct);
                // La forma del corso resta quella, con la grafia nuova.
                await CourseChoices.FollowAsync(db, was, became, ct);
            }
            db.Record(now, user!.Id, StaffActionKinds.FormCorrected, language: proposal.LanguageCode, proposal: replacements[0].Id,
                detail: $"«{Short(proposal.Text)}» → «{Short(check.Normalized)}»");
            await db.SaveChangesAsync(ct);
            await CourseChoices.PruneAsync(db, ct);
            await tx.CommitAsync(ct);
            foreach (var file in files) store.Delete(file);
            PublicEndpoints.Forget(cache, now);
            return Results.Ok(new { approvedId = replacements[0].Id });
        });

        // La proposta è finita sul significato sbagliato della stessa parola italiana («questo» pronome o determinante).
        // In attesa si sposta da sola; approvata si sposta con tutte le righe della stessa grafia. La storia la segue.
        app.MapPost("/v1/proposals/{id:guid}/move", async (Guid id, MoveRequest req, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct, requirePending: false, notOwn: false);
            if (error is not null) return error;
            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == proposal!.UnitId, ct);
            var target = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == req.UnitId, ct);
            // Un modo di dire non ha «altri significati»: due unità con lo stesso significato non sono la stessa parola.
            // Una scheda del corso con più forme è di una sola parola: non ha altri significati.
            if (unit.ProjectId == CourseProject.Id && await CourseView.ByUnitAsync(db, unit.Id, ct) is { HasFields: true })
                return Results.Json(new { error = "invalid_meaning" }, statusCode: 422);
            // Una parola aggiunta da una persona si unisce a una parola dell'archivio che c'è già (anche scritta in un altro modo, anche se
            // era una parola «locale»); le altre si spostano solo sull'altro significato della stessa parola.
            var toExisting = unit.AddedByPeople && target is not null && target.ProjectId == PublicEndpoints.ArchiveId;
            if (!proposal!.IsVariant || unit.ProjectId == PhraseProjects.SayingsId || target is null || !target.Active || target.Id == unit.Id
                || (!toExisting && (target.ProjectId != unit.ProjectId || target.Text != unit.Text)))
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
            // Spostata su un altro significato, non è più la forma del corso di questo.
            await CourseChoices.PruneAsync(db, ct);
            await tx.CommitAsync(ct);
            PublicEndpoints.Forget(cache, now);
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
            var (user, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;
            if (user!.ConsentAt is null || string.IsNullOrEmpty(user.Nickname)) return Results.Json(new { error = "profile_incomplete" }, statusCode: 403);
            var items = (req.Items ?? []).Select(i => (Label: (i.Label ?? "").Trim(), Text: (i.Text ?? "").Trim())).ToList();
            if (items.Count > MaxReasons || items.Any(i => i.Label.Length is 0 or > ReasonLabelMax || i.Text.Length is 0 or > ReasonTextMax
                || TextRules.HasHidden(i.Label, TextRules.EmojiJoiner) || TextRules.HasHidden(i.Text, TextRules.EmojiJoiner)))
                return Results.Json(new { error = "invalid_reasons" }, statusCode: 422);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.RejectionReasons.Where(r => r.LanguageCode == language).ExecuteDeleteAsync(ct);
            db.RejectionReasons.AddRange(items.Select((i, n) => new RejectionReason { Id = Guid.NewGuid(), LanguageCode = language, Label = i.Label, Text = i.Text, Position = n }));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
    }

    internal static (string Label, string Text)[] DefaultReasons(string language)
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
    private static async Task<List<ApprovedForm>> ApprovedForms(LimbasDb db, Guid unitId, string language, CancellationToken ct)
    {
        var forms = await db.Proposals.AsNoTracking().Where(p => p.UnitId == unitId && p.LanguageCode == language && p.Status == ProposalStatus.Approved)
            .OrderBy(p => p.DecidedAt).ThenBy(p => p.Text)
            .Select(p => new
            {
                p.Id, p.Text, p.Place,
                FromSource = (p.Origin == ProposalOrigin.Import && p.CuratorId == null)
                    || db.Proposals.Any(o => o.Id == p.OriginalProposalId && o.Origin == ProposalOrigin.Import && o.CuratorId == null),
                Source = p.Source ?? db.Proposals.Where(o => o.Id == p.OriginalProposalId).Select(o => o.Source).FirstOrDefault(),
                p.License, p.SourceUrl, p.CuratorId,
            }).ToListAsync(ct);
        var ids = forms.Select(f => f.Id).ToList();
        var voices = (await db.Recordings.AsNoTracking().Where(r => ids.Contains(r.ProposalId) && r.Status == RecordingStatus.Approved)
            .OrderBy(r => r.DecidedAt).ToListAsync(ct)).ToLookup(r => r.ProposalId, r => new VoiceRef(r.Id, r.Place, r.DurationMs / 1000.0));
        return forms.Select(f => new ApprovedForm(f.Text, f.Place, f.FromSource, f.Id, voices[f.Id].ToList(), f.Source,
            Credit.Of(f.License, f.Source, f.SourceUrl, f.CuratorId))).ToList();
    }

    /// <summary>Una sola decisione alla volta per frase: chi arriva insieme va in fila, ritiri compresi.</summary>
    private static async Task LockUnit(LimbasDb db, Guid unitId, string language, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {unitId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.proposals WHERE \"UnitId\" = {unitId} AND \"LanguageCode\" = {language} FOR UPDATE", ct);
    }
}
