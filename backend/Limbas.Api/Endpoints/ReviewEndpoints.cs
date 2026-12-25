// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Revisione dei curatori (piano §4, §6.2): coda, approva, correggi e approva, rifiuta, annulla.</summary>
public static partial class ReviewEndpoints
{
    public static readonly TimeSpan UndoWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Se la proposta ha una voce va detto che cosa se ne fa: `Voice` = «approve» o «reject» (con `VoiceReason`);
    /// correggendo la grafia, `VoiceSays` = la voce dice proprio la forma corretta.
    /// </summary>
    /// <remarks>
    /// Per le parole aggiunte da una persona: `Italian` = la parola italiana corretta, `Meaning` = cosa vuol dire, corretto.
    /// Solo per i modi di dire: `Join` = «è lo stesso proverbio» di quell'unità, `Separate` = non è lo stesso di quello suggerito;
    /// `Meaning`, `Literal`, `Usage` = le correzioni del curatore (assenti = com'erano).
    /// Solo per le schede del corso con più forme: `Forms` = le forme corrette (chiave → testo), al posto di `Text`.
    /// </remarks>
    public record ApproveRequest(string? Text, string? Voice = null, string? VoiceReason = null, bool? VoiceSays = null,
        Guid? Join = null, bool? Separate = null, string? Meaning = null, string? Literal = null, string? Usage = null,
        Dictionary<string, string?>? Forms = null, string? Italian = null, Dictionary<Guid, VoiceChoice>? SupporterVoices = null);
    /// <summary>La decisione su una voce di chi sostiene: `Voice` = «approve» o «reject» (con `Reason`, 1-500 caratteri).</summary>
    public record VoiceChoice(string? Voice, string? Reason = null);
    /// <summary>La proposta ha cambiato unità approvandola: serve per «Annulla».</summary>
    private const string JoinedPrefix = "unito:";
    private const string VoicePrefix = "voce:";
    private const string MergePrefix = "unione:";
    private const string CopyPrefix = "copia:";
    private const string OtherWord = "Dice un'altra parola.";
    public record RejectRequest(string? Reason);

    public static void MapReview(this IEndpointRouteBuilder app)
    {
        // La coda, una frase alla volta. `exclude` = frasi saltate «decido dopo»; `q` = cerca nel testo delle proposte.
        app.MapGet("/v1/review", async (string language, string? exclude, string? q, string? project, Guid? focus, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (user, error) = await Curator(ctx, auth, db, language, ct);
            if (error is not null) return error;

            var skip = (exclude ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
            var search = (q ?? "").Trim();
            if (search.Length is > 0 and < 3) search = "";

            var pending = db.Proposals.AsNoTracking().Where(p => p.LanguageCode == language && p.Status == ProposalStatus.Pending
                && db.Units.Any(u => u.Id == p.UnitId && (u.Active || u.AddedByPeople)     // una parola nuova in attesa è spenta finché non ha una forma approvata
                    && (project == null || db.Projects.Any(pr => pr.Id == u.ProjectId && pr.Slug == project)))
                && (search == "" || EF.Functions.ILike(p.Text, "%" + search.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%")));
            var unitIds = pending.Select(p => p.UnitId).Distinct();
            var remaining = await unitIds.CountAsync(ct);

            // Le proprie proposte che può decidere solo un altro non entrano nella coda (restano nell'elenco).
            var shared = await db.AnotherCuratorAsync(user!.Id, language, ct);
            var all = await (from p in pending
                             join u in db.Units on p.UnitId equals u.Id
                             select new { p.UnitId, p.AuthorId, p.CreatedAt, u.Priority }).ToListAsync(ct);
            var order = all.GroupBy(x => x.UnitId)
                .Select(g => new { g.Key, g.First().Priority, Oldest = g.Min(x => x.CreatedAt), Count = g.Count(), Mine = shared && g.All(x => x.AuthorId == user.Id) })
                .OrderByDescending(g => g.Priority).ThenBy(g => g.Oldest).ThenBy(g => g.Key).ToList();

            var focused = focus is null ? null : await pending.Where(p => p.Id == focus).Select(p => (Guid?)p.UnitId).SingleOrDefaultAsync(ct);
            var chosen = focused ?? order.Where(g => !g.Mine && !skip.Contains(g.Key)).Select(g => (Guid?)g.Key).FirstOrDefault();
            var next = chosen is null ? null : await db.Units.AsNoTracking().SingleAsync(u => u.Id == chosen, ct);
            var before = order.TakeWhile(g => g.Key != chosen).Sum(g => g.Count);

            // Lo stesso numero di `/review/summary`: la regola unica dei «Numeri» (annullate e spostamenti esclusi).
            var decided = await Limbas.Api.Numbers.StaffDecisions.CountLast24HoursAsync(db, user!.Id, clock.GetUtcNow(), ct);
            if (next is null) return Results.Ok(new { unit = (object?)null, approved = Array.Empty<object>(), proposals = Array.Empty<object>(), remaining, decidedToday = decided, finished = true, pending = all.Count });

            var props = await db.Proposals.AsNoTracking()
                .Where(p => p.UnitId == next.Id && p.LanguageCode == language && p.Status == ProposalStatus.Pending)
                .OrderByDescending(p => db.Supports.Count(s => s.ProposalId == p.Id)).ThenBy(p => p.CreatedAt).ToListAsync(ct);
            var ids = props.Select(p => p.Id).ToList();
            var authors = props.Where(p => p.AuthorId != null).Select(p => p.AuthorId!.Value).ToList();
            var people = await db.Users.AsNoTracking().Where(u => authors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
            var supporters = await (from s in db.Supports.AsNoTracking() join u in db.Users on s.UserId equals u.Id
                                    where ids.Contains(s.ProposalId) select new { s.ProposalId, u.Nickname, u.ShowName }).ToListAsync(ct);
            // La voce di chi ha proposto è una sola; quelle di chi sostiene (una per persona) vanno a parte.
            var pendingVoices = await db.Recordings.AsNoTracking().Where(r => ids.Contains(r.ProposalId) && r.Status == RecordingStatus.Pending).OrderBy(r => r.CreatedAt).ToListAsync(ct);
            var voices = new Dictionary<Guid, Recording>();
            foreach (var r in pendingVoices.Where(r => props.Any(p => p.Id == r.ProposalId && p.AuthorId == r.AuthorId))) voices.TryAdd(r.ProposalId, r);
            var supporterVoices = pendingVoices.Where(r => !voices.ContainsValue(r)).ToList();
            var voiceAuthors = supporterVoices.Where(r => r.AuthorId != null).Select(r => r.AuthorId!.Value).Distinct().ToList();
            var voiceNames = await db.Users.AsNoTracking().Where(u => voiceAuthors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
            var approved = await ApprovedForms(db, next.Id, language, ct);
            var uses = await db.UnitKeys.CountAsync(k => k.UnitId == next.Id, ct);
            var proj = await db.Projects.AsNoTracking().Where(pr => pr.Id == next.ProjectId).Select(pr => new { pr.Slug, pr.AllowsVariants }).SingleAsync(ct);
            // Una scheda del corso: le proposte con più forme portano le loro forme e si controllano campo per campo.
            var card = proj.Slug == CourseProject.Slug ? await CourseView.ByUnitAsync(db, next.Id, ct) : null;
            var forms = card is { HasFields: true } ? await CourseView.FormsAsync(db, ids.Concat(approved.Select(a => a.id)), ct) : [];
            if (card is { HasFields: true }) approved = approved.Select(a => a with { Forms = CourseView.FormsDto(card, forms.GetValueOrDefault(a.id)) }).ToList();
            var current = approved.Select(a => a.text).FirstOrDefault();
            TextCheck Checked(Proposal p) => card is { HasFields: true }
                ? Flatten(CourseRules.Check(card.Card.Kind, next.Text, card.Keys, CourseView.AsInput(forms.GetValueOrDefault(p.Id))))
                : CourseView.CheckText(proj.Slug, card?.Card.Kind, proj.AllowsVariants, next.Text, p.Text);
            var meanings = proj.AllowsVariants && proj.Slug != PhraseProjects.Sayings ? await OtherMeanings(db, next, ct) : [];
            var wordMeans = await WordMeanings(db, ids, ct);
            var sayings = proj.Slug == PhraseProjects.Sayings ? await SayingsInQueue(db, next.Id, language, props, ct) : null;
            // Quasi doppioni: grafie diverse solo per accenti, apostrofi, trattini o spazi, fra approvate e in attesa.
            var spellings = approved.Select(a => a.text).Concat(props.Select(p => p.Text)).ToList();
            // Le copie: stessa grafia e stesso paese fra le proposte in attesa (solo con le varianti); una forma già approvata uguale si decide da sola.
            (string, string) Key(Proposal p) => (p.Text.ToLowerInvariant(), p.Place?.ToLowerInvariant() ?? "");
            var sameAsOf = props.Select(p => proj.AllowsVariants ? approved.FirstOrDefault(a => Key(new Proposal { Text = a.text, Place = a.place }) == Key(p)) : null).ToList();
            var firstOf = props.Select((p, i) => sameAsOf[i] is not null ? -1 : props.FindIndex(x => Key(x) == Key(p) && sameAsOf[props.IndexOf(x)] is null)).ToList();
            List<string> Near(string text) => !proj.AllowsVariants ? [] : spellings
                .Where(s => !string.Equals(s, text, StringComparison.OrdinalIgnoreCase) && TextRules.NearKey(s) == TextRules.NearKey(text))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            return Results.Ok(new
            {
                unit = new
                {
                    id = next.Id, text = next.Text, context = PhraseProjects.Context(proj.Slug, next.Context), section = next.Section, note = next.Note, uses, project = proj.Slug, allowsVariants = proj.AllowsVariants,
                    added = next.AddedByPeople, local = proj.Slug == WordProjects.Local,
                    example = proj.AllowsVariants ? Examples.Find(next.Text, next.Context) : null,
                    meanings,
                },
                card = card is null ? null : CourseView.CardDto(card),
                currentApproved = current,
                approved,
                proposals = props.Select((p, index) => new
                {
                    id = p.Id, text = p.Text, place = p.Place, fromApp = p.Origin == ProposalOrigin.Import, createdAt = p.CreatedAt,
                    blocked = shared && p.AuthorId == user!.Id,
                    author = p.AuthorNameHidden ? "una persona" : Display(p.AuthorId is { } a && people.TryGetValue(a, out var au) ? au : null),
                    suspended = p.AuthorId is { } s && people.TryGetValue(s, out var su) && su.IsSuspended,
                    own = p.AuthorId == user!.Id,
                    supports = supporters.Count(s => s.ProposalId == p.Id),
                    supporters = supporters.Where(s => s.ProposalId == p.Id).Take(5).Select(s => s.ShowName && s.Nickname != null ? s.Nickname : "una persona"),
                    muchLonger = card is not { HasFields: true } && p.Text.Length > next.Text.Length * 2 + 20,
                    check = Checked(p).Errors,
                    warnings = proj.AllowsVariants ? Checked(p).Warnings : [],
                    forms = CourseView.FormsDto(card, forms.GetValueOrDefault(p.Id)),
                    means = wordMeans.GetValueOrDefault(p.Id),
                    saying = sayings?.GetValueOrDefault(p.Id),
                    near = Near(p.Text),
                    voice = voices.TryGetValue(p.Id, out var v) ? new { id = v.Id, seconds = v.DurationMs / 1000.0, place = v.Place, otherSpeaker = v.OtherSpeaker } : null,
                    supporterVoices = supporterVoices.Where(r => r.ProposalId == p.Id)
                        .Select(r => new { id = r.Id, seconds = r.DurationMs / 1000.0, place = r.Place, otherSpeaker = r.OtherSpeaker, by = Display(r.AuthorId is { } ra ? voiceNames.GetValueOrDefault(ra) : null) }),
                    copyOf = proj.AllowsVariants && firstOf[index] is >= 0 && firstOf[index] != index ? (int?)firstOf[index] : null,
                    copies = proj.AllowsVariants && firstOf[index] == index ? firstOf.Select((f, j) => (f, j)).Where(x => x.f == index && x.j != index).Select(x => x.j).ToList() : [],
                    sameAs = sameAsOf[index] is { } same ? new { id = same.id, text = same.text, place = same.place, voices = same.voices.Count } : null,
                    // La stessa grafia è già nell'archivio: la voce si aggiunge a quella riga.
                    sameSpelling = approved.Any(a => string.Equals(a.text, p.Text, StringComparison.OrdinalIgnoreCase)),
                    // Il paese si controlla solo dove si sa che lingua si parla; i vecchi nomi scritti a mano si segnalano.
                    placeLanguage = Comuni.AcceptedLanguages(p.Place) is { Count: > 0 } spoken && !spoken.Contains(language) ? spoken[0] : null,
                    placeUnknown = p.Place != null && Comuni.Find(p.Place) == null,
                }),
                remaining, decidedToday = decided, finished = false, pending = all.Count, before,
            });
        });

        app.MapPost("/v1/proposals/{id:guid}/approve", async (Guid id, ApproveRequest req, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            var (unitText, slug) = await TextAndProject(db, proposal!.UnitId, ct);
            var card = slug == CourseProject.Slug ? await CourseView.ByUnitAsync(db, proposal.UnitId, ct) : null;
            if (card is not { HasFields: true } && req.Forms is not null) return Results.Json(new { error = "no_fields" }, statusCode: 422);

            string? corrected = null;
            Dictionary<string, string>? correctedForms = null;
            if (card is { HasFields: true })
            {
                // Una scheda con più forme si approva e si corregge per forme, mai per testo: il testo è il riassunto.
                if (!string.IsNullOrWhiteSpace(req.Text)) return Results.Json(new { error = "use_forms" }, statusCode: 422);
                var written = await db.ProposalForms.AsNoTracking().Where(f => f.ProposalId == id).ToListAsync(ct);
                var check = CourseRules.Check(card.Card.Kind, unitText, card.Keys, req.Forms ?? CourseView.AsInput(written));
                if (!check.Ok) return Results.Json(new { error = "invalid_forms", errors = check.Errors }, statusCode: 422);
                if (req.Forms is not null && !CourseRules.Same(check.Forms, written.ToDictionary(f => f.Key, f => f.Text)))
                {
                    correctedForms = check.Forms;
                    corrected = check.Summary;
                }
            }
            else
            {
                var kind = card?.Card.Kind ?? (slug == CourseProject.Slug ? await CourseView.KindOfUnitAsync(db, proposal.UnitId, ct) : null);
                if (!string.IsNullOrWhiteSpace(req.Text))
                {
                    var check = CourseView.CheckText(slug, kind, proposal.IsVariant, unitText, req.Text);
                    if (!check.Ok) return Results.Json(new { error = "invalid_text", errors = check.Errors }, statusCode: 422);
                    corrected = check.Normalized;
                    if (corrected == proposal.Text) corrected = null;       // «correzione» uguale all'originale: è un'approvazione semplice
                }

                if (corrected is null && string.IsNullOrWhiteSpace(req.Text)
                    && !CourseView.CheckText(slug, kind, proposal.IsVariant, unitText, proposal.Text).Ok)
                    return Results.Json(new { error = "invalid_text" }, statusCode: 422);
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Una sola decisione alla volta per frase: due approvazioni insieme vanno in fila.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {proposal!.UnitId} FOR UPDATE", ct);
            // Si bloccano anche le proposte della frase: un ritiro fatto nello stesso momento aspetta e poi trova la proposta già decisa.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.proposals WHERE \"UnitId\" = {proposal!.UnitId} AND \"LanguageCode\" = {proposal.LanguageCode} FOR UPDATE", ct);
            var fresh = await db.Proposals.SingleAsync(p => p.Id == id, ct);
            if (fresh.Status != ProposalStatus.Pending) return Results.Json(new { error = "already_decided" }, statusCode: 409);

            SayingDetail? detail = null;
            if (slug == PhraseProjects.Sayings)
            {
                detail = await db.Sayings.SingleAsync(d => d.ProposalId == id, ct);
                if (await ApproveSaying(db, req, fresh, detail, user!.Id, now, ct) is { } refused) return refused;
            }
            // Una parola aggiunta da una persona: il curatore può correggere la parola italiana e cosa vuol dire.
            string? wordMeaning = null;
            if (slug != PhraseProjects.Sayings)
            {
                var unitRow = await db.Units.SingleAsync(u => u.Id == fresh.UnitId, ct);
                if (unitRow is { Active: true, AddedByPeople: true } && req.Italian is not null) return Results.Json(new { error = "already_active" }, statusCode: 409);
                var (m, wordRefused) = await WordEdits(db, unitRow, slug, req.Italian, req.Meaning, user!, fresh.LanguageCode, ct);
                if (wordRefused is not null) return wordRefused;
                wordMeaning = m;
            }

            // Testo e voce si decidono separatamente: la decisione sulla voce si dice sempre.
            var voice = await db.Recordings.SingleOrDefaultAsync(r => r.ProposalId == id && r.Status == RecordingStatus.Pending && r.AuthorId == fresh.AuthorId, ct);
            var supporterRows = await db.Recordings.Where(r => r.ProposalId == id && r.Status == RecordingStatus.Pending && r.AuthorId != fresh.AuthorId).OrderBy(r => r.CreatedAt).ToListAsync(ct);
            var keepVoice = false;
            string? voiceReason = null;
            if (voice is not null)
            {
                if (corrected is not null)
                {
                    if (req.VoiceSays is null) return Results.Json(new { error = "voice_decision_required" }, statusCode: 422);
                    keepVoice = req.VoiceSays.Value;
                    voiceReason = keepVoice ? null : OtherWord;
                }
                else
                {
                    if (req.Voice is not ("approve" or "reject")) return Results.Json(new { error = "voice_decision_required" }, statusCode: 422);
                    keepVoice = req.Voice == "approve";
                    voiceReason = keepVoice ? null : (req.VoiceReason ?? "").Trim();
                    if (!keepVoice && (voiceReason!.Length is 0 or > 500 || TextRules.HasHidden(voiceReason, TextRules.EmojiJoiner))) return Results.Json(new { error = "reason_required" }, statusCode: 400);
                }
                if (keepVoice && await ApprovedVoices(db, fresh.UnitId, fresh.LanguageCode, corrected ?? fresh.Text, voice.Place, ct) >= VoiceEndpoints.MaxPerFormAndPlace)
                    return Results.Json(new { error = "voice_limit" }, statusCode: 409);
                voice.Status = keepVoice ? RecordingStatus.Approved : RecordingStatus.Rejected;
                voice.Reason = voiceReason;
                voice.DecidedById = user!.Id;
                voice.DecidedAt = now;
            }
            // Ogni voce di chi sostiene si decide una per una; se la forma c'è già approvata seguono la voce di chi propone (ramo `voce:`).
            var supporterKept = new List<Recording>();
            foreach (var sv in supporterRows)
            {
                var keep = false;
                string? why = null;
                if (corrected is not null)
                {
                    if (req.VoiceSays is null) return Results.Json(new { error = "voice_decision_required" }, statusCode: 422);
                    keep = req.VoiceSays.Value;
                    why = keep ? null : OtherWord;
                }
                else
                {
                    var choice = req.SupporterVoices?.GetValueOrDefault(sv.Id);
                    if (choice?.Voice is not ("approve" or "reject")) return Results.Json(new { error = "voice_decision_required" }, statusCode: 422);
                    keep = choice.Voice == "approve";
                    why = keep ? null : (choice.Reason ?? "").Trim();
                    if (!keep && (why!.Length is 0 or > 500 || TextRules.HasHidden(why, TextRules.EmojiJoiner))) return Results.Json(new { error = "reason_required" }, statusCode: 400);
                }
                sv.Status = keep ? RecordingStatus.Approved : RecordingStatus.Rejected;
                sv.Reason = why;
                sv.DecidedById = user!.Id;
                sv.DecidedAt = now;
                if (keep) supporterKept.Add(sv);
            }
            var votedVoices = (keepVoice ? 1 : 0) + supporterKept.Count;
            if (supporterKept.Count > 0 && fresh.Place is { } votedPlace
                && await ApprovedVoices(db, fresh.UnitId, fresh.LanguageCode, corrected ?? fresh.Text, votedPlace, ct) + votedVoices > VoiceEndpoints.MaxPerFormAndPlace)
                return Results.Json(new { error = "voice_limit" }, statusCode: 409);

            // Con le varianti non si approvano due forme uguali (stesso testo e luogo, maiuscole a parte).
            // Se però c'è una voce da tenere, si aggiunge alla forma che c'è già e la proposta si chiude lì.
            if (fresh.IsVariant && await DuplicateApproved(db, fresh.UnitId, fresh.LanguageCode, corrected ?? fresh.Text, fresh.Place, fresh.Id, ct))
            {
                if ((voice is null || !keepVoice) && supporterKept.Count == 0) return Results.Json(new { error = "duplicate_variant" }, statusCode: 409);
                var existing = await SameForm(db, fresh.UnitId, fresh.LanguageCode, corrected ?? fresh.Text, fresh.Place, fresh.Id).Select(x => x.Id).FirstAsync(ct);
                if (voice is not null && keepVoice) voice.ProposalId = existing;
                foreach (var kept in supporterKept) kept.ProposalId = existing;
                fresh.Status = ProposalStatus.Superseded;
                fresh.CuratorId = user!.Id;
                fresh.DecidedAt = now;
                db.ProposalEvents.Add(Event(fresh.Id, ProposalStatus.Pending, ProposalStatus.Superseded, user.Id, $"{VoicePrefix}{existing}", now));
                if (fresh.AuthorId == user.Id)
                    db.Record(now, user.Id, StaffActionKinds.SelfDecision, language: fresh.LanguageCode, proposal: existing, detail: fresh.Text);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return Results.Ok(new { approvedId = existing, corrected = false, voiceAdded = true });
            }

            var approved = fresh;
            if (corrected is not null)
            {
                approved = new Proposal
                {
                    Id = Guid.NewGuid(), UnitId = fresh.UnitId, LanguageCode = fresh.LanguageCode, Text = corrected,
                    AuthorId = user!.Id, Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = now,
                    OriginalProposalId = fresh.Id, Place = fresh.Place, IsVariant = fresh.IsVariant,
                    // Chi corregge una forma importata non entra nei ringraziamenti (le importate non contano per nessuno).
                    AuthorNameHidden = fresh.Origin == ProposalOrigin.Import,
                };
                db.Proposals.Add(approved);
                if (detail is not null) db.Sayings.Add(detail.For(approved.Id));
                if (slug != PhraseProjects.Sayings) await CopyMeaning(db, fresh.Id, approved.Id, wordMeaning, ct);
                if (correctedForms is not null) db.ProposalForms.AddRange(correctedForms.Select(f => new ProposalForm { ProposalId = approved.Id, Key = f.Key, Text = f.Value }));
                await db.SaveChangesAsync(ct);
            }

            // Prima si toglie di mezzo ciò che c'era (l'indice permette una sola approvata), poi si approva.
            // Con le varianti le altre restano dov'erano: si toglie solo l'originale che la correzione sostituisce.
            var isVariant = fresh.IsVariant;
            var others = await db.Proposals.Where(p => p.UnitId == fresh.UnitId && p.LanguageCode == fresh.LanguageCode && p.Id != approved.Id
                && (!isVariant ? (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved) : (p.Id == fresh.Id && p.Status == ProposalStatus.Pending))).ToListAsync(ct);
            foreach (var o in others)
            {
                db.ProposalEvents.Add(Event(o.Id, o.Status, ProposalStatus.Superseded, user!.Id, $"scelta:{approved.Id}", now));
                o.Status = ProposalStatus.Superseded;
            }
            await db.SaveChangesAsync(ct);

            db.ProposalEvents.Add(Event(approved.Id, approved.Id == fresh.Id ? ProposalStatus.Pending : null, ProposalStatus.Approved, user!.Id,
                corrected is not null ? $"correzione:{fresh.Id}" : fresh.AuthorId == user.Id ? "autoapprovazione" : null, now));
            approved.Status = ProposalStatus.Approved;
            if (voice is not null && keepVoice) voice.ProposalId = approved.Id;
            foreach (var kept in supporterKept) kept.ProposalId = approved.Id;
            approved.CuratorId = user.Id;
            approved.DecidedAt = now;
            if (wordMeaning is not null && approved.Id == fresh.Id) await SetMeaning(db, approved.Id, wordMeaning, ct);
            if (fresh.AuthorId == user.Id)       // unico curatore della lingua: permesso, ma segnato
                db.Record(now, user.Id, StaffActionKinds.SelfDecision, language: fresh.LanguageCode, proposal: approved.Id, detail: approved.Text);
            await db.SaveChangesAsync(ct);
            await CourseChoices.PruneAsync(db, ct);
            await tx.CommitAsync(ct);
            PublicEndpoints.Forget(cache, now);
            return Results.Ok(new { approvedId = approved.Id, corrected = corrected is not null });
        });

        app.MapPost("/v1/proposals/{id:guid}/reject", async (Guid id, RejectRequest req, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var reason = (req.Reason ?? "").Trim();
            if (reason.Length is 0 or > 500 || TextRules.HasHidden(reason, TextRules.EmojiJoiner)) return Results.Json(new { error = "reason_required" }, statusCode: 400);
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct);
            if (error is not null) return error;
            var now = clock.GetUtcNow();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {proposal!.UnitId} FOR UPDATE", ct);
            // Si bloccano anche le proposte della frase: un ritiro fatto nello stesso momento aspetta e poi trova la proposta già decisa.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.proposals WHERE \"UnitId\" = {proposal!.UnitId} AND \"LanguageCode\" = {proposal.LanguageCode} FOR UPDATE", ct);
            var fresh = await db.Proposals.SingleAsync(p => p.Id == id, ct);
            if (fresh.Status != ProposalStatus.Pending) return Results.Json(new { error = "already_decided" }, statusCode: 409);
            fresh.Status = ProposalStatus.Rejected;
            fresh.RejectionReason = reason;
            fresh.CuratorId = user!.Id;
            fresh.DecidedAt = now;
            db.ProposalEvents.Add(Event(fresh.Id, ProposalStatus.Pending, ProposalStatus.Rejected, user.Id, reason, now));
            // Rifiutata la forma, la voce se ne va con lei (il file si cancella passato il tempo di annullare).
            foreach (var v in await db.Recordings.Where(r => r.ProposalId == id && r.Status == RecordingStatus.Pending).ToListAsync(ct))
            {
                v.Status = RecordingStatus.Rejected;
                v.Reason = reason;
                v.DecidedById = user.Id;
                v.DecidedAt = now;
            }
            if (fresh.AuthorId == user.Id)
                db.Record(now, user.Id, StaffActionKinds.SelfDecision, language: fresh.LanguageCode, proposal: fresh.Id, detail: fresh.Text, reason: reason);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        // «Annulla» subito dopo una decisione: solo chi l'ha presa, e solo finché la frase non è stata decisa di nuovo.
        app.MapPost("/v1/proposals/{id:guid}/undo", async (Guid id, HttpContext ctx, AuthService auth,
            LimbasDb db, TimeProvider clock, Microsoft.Extensions.Caching.Memory.IMemoryCache cache, CancellationToken ct) =>
        {
            var (user, error, proposal) = await Decide(id, ctx, auth, db, ct, requirePending: false, notOwn: false);
            if (error is not null) return error;
            var now = clock.GetUtcNow();

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {proposal!.UnitId} FOR UPDATE", ct);
            var p = await db.Proposals.SingleAsync(x => x.Id == id, ct);
            // Una voce aggiunta a una forma che c'era già: la proposta è chiusa come «superata», ma è una decisione che si annulla.
            var voiceAdded = p.Status == ProposalStatus.Superseded
                && await db.ProposalEvents.AnyAsync(e => e.ProposalId == id && e.At >= p.DecidedAt && (e.Reason!.StartsWith(VoicePrefix) || e.Reason!.StartsWith(CopyPrefix)), ct);
            if (p.CuratorId != user!.Id || p.DecidedAt is null || now - p.DecidedAt > UndoWindow
                || (p.Status != ProposalStatus.Approved && p.Status != ProposalStatus.Rejected && !voiceAdded)
                // Dopo uno spostamento la decisione non si annulla più: la storia sarebbe su un altro significato.
                || await db.ProposalEvents.AnyAsync(e => e.ProposalId == id && e.At >= p.DecidedAt && e.Reason!.StartsWith(MovedPrefix), ct))
                return Results.Json(new { error = "not_undoable" }, statusCode: 409);

            var was = p.Status;
            var decidedAt = p.DecidedAt!.Value;
            if (was == ProposalStatus.Rejected && !p.IsVariant && await db.Proposals.AnyAsync(x => x.UnitId == p.UnitId && x.LanguageCode == p.LanguageCode && x.Status == ProposalStatus.Approved, ct))
                return Results.Json(new { error = "not_undoable" }, statusCode: 409);
            var isCorrection = p.OriginalProposalId != null && p.Status == ProposalStatus.Approved && p.AuthorId == user.Id;
            // 1) la decisione stessa (prima di rimettere in piedi un'eventuale vecchia approvata)
            p.Status = isCorrection ? ProposalStatus.Withdrawn : ProposalStatus.Pending;
            p.CuratorId = isCorrection ? p.CuratorId : null;
            p.DecidedAt = null;
            p.RejectionReason = null;
            db.ProposalEvents.Add(Event(p.Id, was, p.Status, user.Id, "annullata", now));
            // La voce decisa insieme torna in attesa sulla proposta con cui era arrivata, se il file c'è ancora.
            // Le righe si bloccano prima di leggerle: la pulizia non toglie il file mentre si annulla.
            // Un'unione si annulla tutta insieme: anche le copie chiuse e le loro voci tornano com'erano.
            var mergeReason = MergePrefix + id;
            var merged = was != ProposalStatus.Approved ? [] : await db.ProposalEvents
                .Where(e => e.Reason == mergeReason && e.ToStatus == ProposalStatus.Superseded && e.At >= decidedAt).Select(e => e.ProposalId).ToListAsync(ct);
            var origins = merged.Append(id).Append(p.OriginalProposalId ?? Guid.Empty).ToList();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM limbas.recordings WHERE \"SubmittedProposalId\" = ANY({origins.ToArray()}) FOR UPDATE", ct);
            var restorable = await db.Recordings.Where(r => origins.Contains(r.SubmittedProposalId)
                && r.DecidedById == user.Id && r.DecidedAt == decidedAt && r.FileName != null).OrderBy(r => r.CreatedAt).ToListAsync(ct);
            // Il tetto di tre voci per forma e paese vale anche qui: nel frattempo ne può essere entrata un'altra. Le voci oltre il tetto restano rifiutate (quelle approvate si rifiutano).
            var room = new Dictionary<string, int>();
            foreach (var v in restorable)
            {
                if (p.IsVariant && v.Place is { } place)
                {
                    var key = place.ToLower();
                    if (!room.TryGetValue(key, out var free))
                    {
                        var others = await VoiceEndpoints.VoicesOf(db, p.UnitId, p.LanguageCode, p.Text, place, ct)
                            - restorable.Count(x => x.Status == RecordingStatus.Approved && x.Place != null && x.Place.ToLower() == key);
                        free = VoiceEndpoints.MaxPerFormAndPlace - others;
                    }
                    if (free <= 0)
                    {
                        room[key] = 0;
                        if (v.Status == RecordingStatus.Approved)
                        {
                            v.Status = RecordingStatus.Rejected;
                            v.Reason = string.Format(OverLimit, p.Text, " per " + place);
                        }
                        continue;
                    }
                    room[key] = free - 1;
                }
                v.ProposalId = v.SubmittedProposalId;
                v.Status = RecordingStatus.Pending;
                v.Reason = null;
                v.DecidedById = null;
                v.DecidedAt = null;
            }
            await db.SaveChangesAsync(ct);
            // Una copia chiusa dall'unione non la tocca nessun altro finché è «superata» (le decisioni si prendono solo su proposte in attesa).
            foreach (var copy in await db.Proposals.Where(x => merged.Contains(x.Id) && x.Status == ProposalStatus.Superseded).ToListAsync(ct))
            {
                copy.Status = ProposalStatus.Pending;
                copy.CuratorId = null;
                copy.DecidedAt = null;
                db.ProposalEvents.Add(Event(copy.Id, ProposalStatus.Superseded, ProposalStatus.Pending, user.Id, "annullata", now));
            }
            await db.SaveChangesAsync(ct);

            // 2) ciò che quella scelta aveva messo da parte torna com'era
            var reason = $"scelta:{id}";
            var moved = was != ProposalStatus.Approved ? [] : await db.ProposalEvents.Where(e => e.Reason == reason && e.ToStatus == ProposalStatus.Superseded && e.At >= decidedAt).ToListAsync(ct);
            foreach (var e in moved)
            {
                var o = await db.Proposals.SingleAsync(x => x.Id == e.ProposalId, ct);
                if (o.Status != ProposalStatus.Superseded) continue;
                var back = e.FromStatus ?? ProposalStatus.Pending;
                if (back == ProposalStatus.Approved && o.IsVariant && await DuplicateApproved(db, o.UnitId, o.LanguageCode, o.Text, o.Place, o.Id, ct))
                    return Results.Json(new { error = "duplicate_variant" }, statusCode: 409);      // la transazione non conferma nulla
                o.Status = back;
                db.ProposalEvents.Add(Event(o.Id, ProposalStatus.Superseded, o.Status, user.Id, "annullata", now));
            }
            await db.SaveChangesAsync(ct);
            // Se approvando era passata a un altro proverbio (o si era staccata), torna dov'era.
            var original = p.OriginalProposalId;
            foreach (var e in await db.ProposalEvents.Where(e => (e.ProposalId == id || e.ProposalId == original)
                         && e.At >= decidedAt && e.Reason!.StartsWith(JoinedPrefix)).ToListAsync(ct))
                (await db.Proposals.SingleAsync(x => x.Id == e.ProposalId, ct)).UnitId = Guid.Parse(e.Reason![JoinedPrefix.Length..]);
            await db.SaveChangesAsync(ct);
            // Una forma che non è più approvata non è più la forma del corso.
            await CourseChoices.PruneAsync(db, ct);
            await tx.CommitAsync(ct);
            PublicEndpoints.Forget(cache, now);
            return Results.NoContent();
        });
    }

    /// <summary>Gli errori e gli avvisi di una scheda compilata, nella forma del controllo di un testo.</summary>
    private static TextCheck Flatten(CourseFormsCheck c) => new(c.Summary, CourseView.Flat(c.Errors).ToList(), CourseView.Flat(c.Warnings).ToList());

    private static IQueryable<Proposal> SameForm(LimbasDb db, Guid unitId, string language, string text, string? place, Guid except)
    {
        var t = text.ToLower();
        var pl = place?.ToLower();
        return db.Proposals.Where(x => x.UnitId == unitId && x.LanguageCode == language && x.Status == ProposalStatus.Approved && x.Id != except
            && x.Text.ToLower() == t && (x.Place == null ? pl == null : x.Place.ToLower() == pl));
    }

    private static Task<int> ApprovedVoices(LimbasDb db, Guid unitId, string language, string text, string place, CancellationToken ct)
    {
        var t = text.ToLower();
        var where = place.ToLower();
        return db.Recordings.CountAsync(r => r.Status == RecordingStatus.Approved && r.Place.ToLower() == where
            && db.Proposals.Any(p => p.Id == r.ProposalId && p.UnitId == unitId && p.LanguageCode == language && p.Text.ToLower() == t), ct);
    }

    /// <summary>Esiste già un'altra forma approvata con lo stesso testo e luogo (senza distinzione di maiuscole)?</summary>
    private static Task<bool> DuplicateApproved(LimbasDb db, Guid unitId, string language, string text, string? place, Guid except, CancellationToken ct)
    {
        var t = text.ToLower();
        var pl = place?.ToLower();
        return db.Proposals.AnyAsync(x => x.UnitId == unitId && x.LanguageCode == language && x.Status == ProposalStatus.Approved && x.Id != except
            && x.Text.ToLower() == t && (x.Place == null ? pl == null : x.Place.ToLower() == pl), ct);
    }

    private static ProposalEvent Event(Guid proposal, ProposalStatus? from, ProposalStatus to, Guid actor, string? reason, DateTimeOffset at) =>
        new() { Id = Guid.NewGuid(), ProposalId = proposal, FromStatus = from, ToStatus = to, ActorId = actor, Reason = reason, At = at };

    /// <summary>Nome da mostrare ai curatori: il soprannome solo se la persona ha scelto di mostrarlo.</summary>
    private static string Display(User? u) => u is null ? "l'app" : u.ShowName && u.Nickname != null ? u.Nickname : "una persona";

    /// <summary>Curatore della lingua: solo chi è assegnato a quella lingua decide su di essa.</summary>
    private static async Task<(User?, IResult?)> Curator(HttpContext ctx, AuthService auth, LimbasDb db, string language, CancellationToken ct)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401));
        if (!await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == language, ct))
            return (null, Results.Json(new { error = "not_a_curator" }, statusCode: 403));
        return (user, null);
    }

    private static async Task<(User?, IResult?, Proposal?)> Decide(Guid id, HttpContext ctx, AuthService auth, LimbasDb db,
        CancellationToken ct, bool requirePending = true, bool notOwn = true)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401), null);
        if (user.ConsentAt is null || user.Nickname is null) return (null, Results.Json(new { error = "profile_incomplete" }, statusCode: 403), null);
        var p = await db.Proposals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return (null, Results.NotFound(new { error = "not_found" }), null);
        // La lingua si legge dalla proposta, non dalla richiesta: un curatore non può decidere su una lingua non sua.
        if (!await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == p.LanguageCode, ct))
            return (null, Results.Json(new { error = "not_a_curator" }, statusCode: 403), null);
        if (requirePending && p.Status != ProposalStatus.Pending)
            return (null, Results.Json(new { error = "already_decided" }, statusCode: 409), null);
        // Niente auto-approvazione: la propria proposta la decide un altro curatore, se la lingua ne ha uno.
        if (notOwn && p.AuthorId == user.Id && await db.AnotherCuratorAsync(user.Id, p.LanguageCode, ct))
            return (null, Results.Json(new { error = "own_proposal" }, statusCode: 403), null);
        return (user, null, p);
    }
}
