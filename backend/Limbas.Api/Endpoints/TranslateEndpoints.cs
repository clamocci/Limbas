// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Api.Metrics;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Macondo;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

public static class TranslateEndpoints
{
    public const int MaxProposalsPerHour = 120;

    /// <summary>Il paese si sceglie dall'elenco dei comuni (`Comune`; `Place` vale uguale): ciò che non c'è si rifiuta.</summary>
    public record ProposalRequest(string? Language, string? Text, string? Place = null, string? Comune = null);
    public record SkipRequest(string? Language);

    public static void MapTranslate(this IEndpointRouteBuilder app)
    {
        // Avanzamento: pubblico e anonimo, con il limite per IP delle altre rotte pubbliche e in cache per poco (si rifà dopo ogni approvazione).
        app.MapGet("/v1/projects/{slug}/progress", async (string slug, LimbasDb db, CatalogBuilder catalog, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            var seconds = PublicEndpoints.CatalogCacheSeconds(config);
            var cacheKey = PublicEndpoints.CatalogKey("progress", slug);
            if (seconds > 0 && cache.TryGetValue(cacheKey, out object? hit) && hit is not null) return Results.Ok(hit);
            var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Slug == slug, ct);
            // I modi di dire in attesa li vede solo chi li ha mandati: di qui non si sfogliano.
            // Le schede del corso hanno la loro strada (/v1/course): di qui non si sfogliano.
            // Le parole locali (senza una parola uguale in italiano) si trovano cercandole: non si propongono a nessuno.
            if (project is null || project.Slug == PhraseProjects.Sayings || project.Slug == CourseProject.Slug || project.Slug == WordProjects.Local) return Results.NotFound(new { error = "not_found" });

            // Nell'archivio «N di 3000» e le barre per categoria contano solo il nucleo (Unit.Core): le altre parole dell'elenco e quelle
            // che il corso ha aggiunto non entrano né al numeratore né al denominatore. `inArchive` conta invece tutte le parole con una forma approvata.
            var archive = project.Slug == "archivio";
            var units = await db.Units.AsNoTracking().Where(u => u.ProjectId == project.Id && u.Active && (!archive || u.Core))
                .Select(u => new { u.Id, u.Section }).ToListAsync(ct);
            var languages = (await db.Languages.AsNoTracking().OrderBy(l => l.Name).ToListAsync(ct)).Where(l => l.ListedIn(project)).ToList();
            var proposals = await db.Proposals.AsNoTracking()
                .Where(p => db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == project.Id && u.Active && (!archive || u.Core))
                            && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Pending))
                .Select(p => new { p.UnitId, p.LanguageCode, p.Status }).ToListAsync(ct);
            // Tutte le parole dell'archivio (nucleo o no, del corso comprese) con almeno una forma approvata, per lingua.
            var inArchive = !archive ? [] : (await db.Proposals.AsNoTracking()
                .Where(p => p.Status == ProposalStatus.Approved && db.Units.Any(u => u.Id == p.UnitId && u.ProjectId == project.Id && u.Active))
                .Select(p => new { p.UnitId, p.LanguageCode }).Distinct().ToListAsync(ct))
                .GroupBy(p => p.LanguageCode).ToDictionary(g => g.Key, g => g.Count());

            var defined = await db.ProjectSections.AsNoTracking().Where(x => x.ProjectId == project.Id && x.Active).ToListAsync(ct);
            var result = new List<object>();
            foreach (var l in languages)
            {
                var approved = proposals.Where(p => p.LanguageCode == l.Code && p.Status == ProposalStatus.Approved)
                    .Select(p => p.UnitId).ToHashSet();
                var pending = proposals.Where(p => p.LanguageCode == l.Code && p.Status == ProposalStatus.Pending)
                    .Select(p => p.UnitId).ToHashSet();
                var sections = Sections(units.Select(u => (u.Id, u.Section)).ToList(), defined, approved);
                result.Add(new
                {
                    code = l.Code, name = l.Name, open = l.OpenIn(project),
                    total = units.Count, approved = approved.Count, pending = pending.Except(approved).Count(),
                    inArchive = archive ? inArchive.GetValueOrDefault(l.Code) : approved.Count,
                    sections,
                    contributors = l.OpenIn(project) ? await catalog.ContributorsAsync(project.Id, l.Code, ct) : [],
                    people = l.OpenIn(project) ? (await catalog.ContributorPeopleAsync(project.Id, l.Code, ct)).Select(p => new { name = p.Name, avatar = p.Avatar }).ToList() : [],
                });
            }
            var payload = new { project = project.Slug, languages = result };
            if (seconds > 0) cache.Set(cacheKey, payload, TimeSpan.FromSeconds(seconds));      // solo un progetto che esiste: le chiavi restano poche
            return Results.Ok(payload);
        }).RequireRateLimiting(PublicEndpoints.Policy);

        // La prossima frase da tradurre.
        app.MapGet("/v1/projects/{slug}/next", async (string slug, string language, string? section,
            HttpContext ctx, AuthService auth, LimbasDb db, UnitReservations reservations, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Slug == slug, ct);
            var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == language, ct);
            if (project is null || lang is null || !lang.ListedIn(project) || project.Slug == PhraseProjects.Sayings || project.Slug == CourseProject.Slug || project.Slug == WordProjects.Local) return Results.NotFound(new { error = "not_found" });
            if (!lang.OpenIn(project)) return Results.Json(new { error = "language_closed" }, statusCode: 403);

            // Con le varianti una parola resta proponibile anche se ha già una forma approvata; non lo è più per chi ha già una sua proposta (in attesa o approvata).
            var variants = project.AllowsVariants;
            // Le parole italiane aggiunte da una persona si trovano cercandole: non si propongono, nemmeno finito il nucleo.
            var candidates = db.Units.AsNoTracking().Where(u => u.ProjectId == project.Id && u.Active && !u.AddedByPeople
                && (section == null || (u.Section ?? "Altro") == section)
                && (variants || !db.Proposals.Any(p => p.UnitId == u.Id && p.LanguageCode == language && p.Status == ProposalStatus.Approved))
                // Con le varianti una parola che ha già una proposta in attesa (di chiunque) non si propone mai: se ne occupa chi decide.
                && (!variants || !db.Proposals.Any(p => p.UnitId == u.Id && p.LanguageCode == language && p.Status == ProposalStatus.Pending))
                && !db.Proposals.Any(p => p.UnitId == u.Id && p.LanguageCode == language && p.AuthorId == user.Id
                    && (p.Status == ProposalStatus.Pending || (variants && p.Status == ProposalStatus.Approved)))
                // D12: se ha già detto «Va bene così» a una proposta di questa frase, non la rivede
                // (con le varianti anche se la proposta sostenuta è poi stata approvata o messa da parte)
                && !db.Supports.Any(sp => sp.UserId == user.Id && db.Proposals.Any(p => p.Id == sp.ProposalId
                    && p.UnitId == u.Id && p.LanguageCode == language
                    && (p.Status == ProposalStatus.Pending || (variants && (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Superseded)))))
                // con le varianti, chi ha scritto una proposta che un curatore ha corretto e approvato non la rivede
                && !(variants && db.Proposals.Any(c => c.UnitId == u.Id && c.LanguageCode == language && c.Status == ProposalStatus.Approved
                    && db.Proposals.Any(o => o.Id == c.OriginalProposalId && o.AuthorId == user.Id))));
            var notSkipped = candidates.Where(u => !db.Skips.Any(s => s.UnitId == u.Id && s.LanguageCode == language && s.UserId == user.Id));

            // Una categoria senza frasi caricate (sconosciuta o «in arrivo») non è «finita»: non esiste ancora.
            if (section is not null && !await db.Units.AnyAsync(u => u.ProjectId == project.Id && u.Active && !u.AddedByPeople && (u.Section ?? "Altro") == section, ct))
                return Results.NotFound(new { error = "section_not_found" });

            var remaining = await notSkipped.CountAsync(ct);
            // L'ordine, uguale per tutti: con le varianti prima le parole senza nessuna forma approvata, poi quelle con meno forme approvate;
            // senza varianti prima le frasi senza proposte in attesa, poi quelle con proposte di altri da sostenere. Dentro ogni gruppo il nucleo, la priorità, il testo.
            IOrderedQueryable<Unit> Ordered(IQueryable<Unit> q) => (variants
                ? q.OrderBy(u => db.Proposals.Count(p => p.UnitId == u.Id && p.LanguageCode == language && p.Status == ProposalStatus.Approved))
                : q.OrderBy(u => db.Proposals.Any(p => p.UnitId == u.Id && p.LanguageCode == language && p.Status == ProposalStatus.Pending) ? 1 : 0))
                .ThenByDescending(u => u.Core).ThenByDescending(u => u.Priority).ThenBy(u => u.Text);
            // Una parola data a una persona è sua per cinque minuti: un'altra persona nella stessa lingua ne riceve un'altra (se ce ne sono).
            // Le parole prenotate da altri si escludono nella query; solo se non resta altro se ne dà una prenotata (doppia), senza toglierla a chi la tiene.
            var others = reservations.HeldByOthers(language, user.Id);
            var unitId = reservations.Claim(await Ordered(notSkipped.Where(u => !others.Contains(u.Id))).Select(u => u.Id).Take(50).ToListAsync(ct), project.Id, language, user.Id);
            if (unitId is null && others.Count > 0 && await Ordered(notSkipped).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct) is { } doubled)
            {
                unitId = doubled;
                reservations.Share(project.Id, language, user.Id);
            }
            var skippedOnly = false;
            if (unitId is null)       // finite le altre, si ripropongono le saltate
            {
                // dalla saltata meno di recente, così saltandola di nuovo passa in fondo
                IQueryable<Guid> Again(bool freeOnly) => from u in candidates
                                   join s in db.Skips on u.Id equals s.UnitId
                                   where s.LanguageCode == language && s.UserId == user.Id && (!freeOnly || !others.Contains(u.Id))
                                   orderby s.SkippedAt, u.Core descending, u.Priority descending
                                   select u.Id;
                unitId = reservations.Claim(await Again(true).Take(50).ToListAsync(ct), project.Id, language, user.Id);
                if (unitId is null && others.Count > 0 && await Again(false).Select(u => (Guid?)u).FirstOrDefaultAsync(ct) is { } sharedSkipped)
                {
                    unitId = sharedSkipped;
                    reservations.Share(project.Id, language, user.Id);
                }
                skippedOnly = unitId is not null;
            }
            var unit = unitId is null ? null : await db.Units.AsNoTracking().SingleAsync(u => u.Id == unitId, ct);
            if (unit is null) return Results.Ok(new { unit = (object?)null, approved = Array.Empty<object>(), proposals = Array.Empty<object>(), remaining = 0, finished = true });

            var sectionName = await db.ProjectSections.AsNoTracking()
                .Where(x => x.ProjectId == project.Id && x.Name == (unit.Section ?? "Altro")).Select(x => x.DisplayName).FirstOrDefaultAsync(ct) ?? unit.Section;
            var props = await db.Proposals.AsNoTracking()
                .Where(p => p.UnitId == unit.Id && p.LanguageCode == language && p.Status == ProposalStatus.Pending && p.AuthorId != user.Id)
                .Select(p => new
                {
                    id = p.Id, text = p.Text, place = p.Place, fromApp = p.Origin == ProposalOrigin.Import,
                    supports = db.Supports.Count(s => s.ProposalId == p.Id),
                    supportedByMe = db.Supports.Any(s => s.ProposalId == p.Id && s.UserId == user.Id),
                }).OrderByDescending(p => p.supports).ThenBy(p => p.text).ToListAsync(ct);

            // Le forme già approvate (solo nei progetti con varianti): chi traduce le vede e può aggiungerne un'altra.
            var approved = !variants ? [] : await db.Proposals.AsNoTracking()
                .Where(p => p.UnitId == unit.Id && p.LanguageCode == language && p.Status == ProposalStatus.Approved)
                .OrderBy(p => p.DecidedAt).ThenBy(p => p.Text).Select(p => new { text = p.Text, place = p.Place, wikimedia = p.License == FormLicenses.CcBySa }).ToListAsync(ct);

            return Results.Ok(new
            {
                unit = new
                {
                    id = unit.Id, text = unit.Text, context = unit.Context, section = unit.Section, note = unit.Note,
                    sectionName = sectionName, screen = unit.Screen, maxLength = unit.MaxLength,
                },
                approved,
                proposals = props, remaining, finished = false, repeatedSkipped = skippedOnly,
            });
        });

        app.MapPost("/v1/units/{id:guid}/proposals", async (Guid id, ProposalRequest req, HttpContext ctx,
            AuthService auth, LimbasDb db, TimeProvider clock, UnitReservations reservations, CancellationToken ct) =>
        {
            var (user, error) = await CompleteUser(ctx, auth);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            var (draft, refused) = await Prepare(db, id, req.Language, req.Text, req.Comune, req.Place, user!, now, ct);
            if (refused is not null) return refused;

            // Con le varianti il confronto non distingue le maiuscole (testo e luogo).
            var variants = draft!.Variants;
            var text = draft.Text;
            var place = draft.Place;
            var lowerText = text.ToLower();
            var lowerPlace = place?.ToLower();
            var duplicate = await db.Proposals.AsNoTracking().Where(p => p.UnitId == id && p.LanguageCode == draft.Language
                && (variants ? p.Text.ToLower() == lowerText && (p.Place == null ? lowerPlace == null : p.Place.ToLower() == lowerPlace)
                             : p.Text == text && p.Place == place)
                && (p.Status == ProposalStatus.Pending || p.Status == ProposalStatus.Approved))
                .Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
            if (duplicate is not null) return Results.Json(new { error = "already_proposed", proposalId = duplicate }, statusCode: 409);

            var proposal = NewProposal(db, draft, user!.Id, now);
            await db.SaveChangesAsync(ct);
            reservations.Release(id, draft.Language, user.Id);
            return Results.Json(new { id = proposal.Id, warnings = draft.Warnings }, statusCode: 201);
        }).CountSubmission("parole").OnePerUser();

        app.MapPost("/v1/units/{id:guid}/skip", async (Guid id, SkipRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, UnitReservations reservations, CancellationToken ct) =>
        {
            var (user, error) = await CompleteUser(ctx, auth);
            if (error is not null) return error;
            var language = req.Language ?? "";
            if (!await OpenFor(db, id, language, ct)) return Results.NotFound(new { error = "not_found" });
            var now = clock.GetUtcNow();
            reservations.Release(id, language, user!.Id);
            var updated = await db.Skips.Where(s => s.UnitId == id && s.LanguageCode == language && s.UserId == user!.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.SkippedAt, now), ct);
            if (updated == 0)
            {
                db.Skips.Add(new Skip { Id = Guid.NewGuid(), UnitId = id, LanguageCode = language, UserId = user!.Id, SkippedAt = now });
                try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { /* due salti insieme: va bene */ }
            }
            return Results.NoContent();
        });

        app.MapPost("/v1/proposals/{id:guid}/support", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, UnitReservations reservations, CancellationToken ct) =>
        {
            var (user, error) = await CompleteUser(ctx, auth);
            if (error is not null) return error;
            var p = await db.Proposals.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return Results.NotFound(new { error = "not_found" });
            if (p.Status != ProposalStatus.Pending) return Results.Json(new { error = "not_pending" }, statusCode: 409);
            if (!await OpenFor(db, p.UnitId, p.LanguageCode, ct))
                return Results.Json(new { error = "not_available" }, statusCode: 409);
            if (p.AuthorId == user!.Id) return Results.Json(new { error = "own_proposal" }, statusCode: 403);
            reservations.Release(p.UnitId, p.LanguageCode, user.Id);
            if (!await db.Supports.AnyAsync(s => s.ProposalId == id && s.UserId == user.Id, ct))
            {
                // Sotto il blocco della frase: un sostegno non si infila su una proposta che sta passando di mano.
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {p.UnitId} FOR UPDATE", ct);
                if (!await db.Proposals.AnyAsync(x => x.Id == id && x.Status == ProposalStatus.Pending, ct)) return Results.Json(new { error = "not_pending" }, statusCode: 409);
                db.Supports.Add(new Support { ProposalId = id, UserId = user.Id, CreatedAt = clock.GetUtcNow() });
                try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); } catch (DbUpdateException) { }
            }
            return Results.Ok(new { supports = await db.Supports.CountAsync(s => s.ProposalId == id, ct) });
        });

        app.MapDelete("/v1/proposals/{id:guid}/support", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, AudioStore store, CancellationToken ct) =>
        {
            var (user, error) = await CompleteUser(ctx, auth);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            var unitId = await db.Proposals.AsNoTracking().Where(p => p.Id == id).Select(p => (Guid?)p.UnitId).SingleOrDefaultAsync(ct);
            var files = new List<string?>();
            if (unitId is not null)
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.units WHERE \"Id\" = {unitId} FOR UPDATE", ct);
                var support = await db.Supports.SingleOrDefaultAsync(s => s.ProposalId == id && s.UserId == user!.Id, ct);
                if (support is not null)
                {
                    // Tolto il sostegno si ritira anche la sua voce, se aspetta ancora; una già decisa resta dov'è.
                    if (support.RecordingId is { } rid && await db.Recordings.SingleOrDefaultAsync(r => r.Id == rid && r.Status == RecordingStatus.Pending, ct) is { } voice)
                    {
                        files.Add(voice.FileName);
                        voice.Status = RecordingStatus.Withdrawn; voice.DecidedAt = now; voice.FileName = null;
                    }
                    db.Supports.Remove(support);
                    await db.SaveChangesAsync(ct);
                }
                await tx.CommitAsync(ct);
            }
            foreach (var file in files) store.Delete(file);
            return Results.Ok(new { supports = await db.Supports.CountAsync(s => s.ProposalId == id, ct) });
        });

        // L'autore ritira una proposta finché è in attesa.
        app.MapPost("/v1/proposals/{id:guid}/withdraw", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, AudioStore store, CancellationToken ct) =>
        {
            var (user, error) = await CompleteUser(ctx, auth);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            // Ritirata la proposta si ritira anche la sua voce (e il file si cancella subito); chi la sostiene la eredita.
            // Un sostegno toccato nello stesso istante da un altro (conflitto di scrittura) non è un errore: si riprova una volta.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await using var tx = await db.Database.BeginTransactionAsync(ct);
                    var files = await ProposalHandover.WithdrawAsync(db, id, user!.Id, now, ct);
                    if (files is null) return Results.Json(new { error = "not_withdrawable" }, statusCode: 409);
                    await tx.CommitAsync(ct);
                    foreach (var file in files) store.Delete(file);
                    return Results.NoContent();
                }
                catch (DbUpdateConcurrencyException)
                {
                    db.ChangeTracker.Clear();
                    if (attempt == 1) return Results.Json(new { error = "try_again" }, statusCode: 409);
                }
            }
        });

        // Dopo l'approvazione si toglie il proprio nome, non la frase.
        app.MapPost("/v1/proposals/{id:guid}/hide-name", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (user, error) = await CompleteUser(ctx, auth);
            if (error is not null) return error;
            var changed = await db.Proposals.Where(p => p.Id == id && p.AuthorId == user!.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.AuthorNameHidden, true), ct);
            return changed == 0 ? Results.NotFound(new { error = "not_found" }) : Results.NoContent();
        });

        // «Questa forma c'è già?»: mentre si scrive, per sapere se aggiungere la voce, sostenere o mandare lo stesso. Di chi ha proposto non esce niente.
        app.MapGet("/v1/units/{id:guid}/same-form", async (Guid id, string? language, string? text, string? comune, HttpContext ctx, AuthService auth,
            LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var none = Results.Ok(new { state = "none" });
            var lang = language ?? "";
            if (!await OpenFor(db, id, lang, ct)) return none;
            var unit = await db.Units.AsNoTracking().SingleAsync(u => u.Id == id, ct);
            var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == unit.ProjectId, ct);
            if (!project.AllowsVariants || project.Slug == PhraseProjects.Sayings) return none;
            var kind = project.Slug == CourseProject.Slug ? await CourseView.KindOfUnitAsync(db, id, ct) : null;
            if (kind is not null && CourseRules.HasFields(kind)) return none;
            var check = CourseView.CheckText(project.Slug, kind, true, unit.Text, text ?? "");
            if (!check.Ok) return none;
            var place = string.IsNullOrWhiteSpace(comune) ? null : Comuni.Find(comune)?.Name;
            if (!string.IsNullOrWhiteSpace(comune) && place is null) return none;            // un comune che non conosciamo non è una forma
            // La stessa regola di ogni scrittura: paese e lingua combaciano, prima di ogni altra cosa.
            if (PlaceLanguage.Mismatch(place, lang) is { } mismatch) return mismatch;

            var lower = check.Normalized.ToLower();
            var lowerPlace = place?.ToLower();
            var same = db.Proposals.AsNoTracking().Where(p => p.UnitId == id && p.LanguageCode == lang && p.Text.ToLower() == lower
                && (p.Place == null ? lowerPlace == null : p.Place.ToLower() == lowerPlace));
            var slots = place is null ? 0 : Math.Max(0, VoiceEndpoints.MaxPerFormAndPlace - await VoiceEndpoints.VoicesOf(db, id, lang, check.Normalized, place, ct));
            var approved = await same.Where(p => p.Status == ProposalStatus.Approved).OrderBy(p => p.DecidedAt).Select(p => new { p.Id, p.Text, p.Place }).FirstOrDefaultAsync(ct);
            if (approved is not null)
            {
                var voices = await db.Recordings.CountAsync(r => r.ProposalId == approved.Id && r.Status == RecordingStatus.Approved, ct);
                return Results.Ok(new { state = "approved", formId = approved.Id, text = approved.Text, place = approved.Place, voices, voiceSlots = slots });
            }
            var mine = await same.Where(p => p.Status == ProposalStatus.Pending && p.AuthorId == user.Id).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
            if (mine is not null) return Results.Ok(new { state = "mine", proposalId = mine });
            var pending = await same.Where(p => p.Status == ProposalStatus.Pending).OrderBy(p => p.CreatedAt).Select(p => new { p.Id, p.Text, p.Place }).FirstOrDefaultAsync(ct);
            if (pending is null) return none;
            var support = await db.Supports.AsNoTracking().Where(s => s.ProposalId == pending.Id && s.UserId == user.Id).Select(s => new { Voice = s.RecordingId != null }).FirstOrDefaultAsync(ct);
            return Results.Ok(new
            {
                state = "pending", proposalId = pending.Id, text = pending.Text, place = pending.Place,
                supportedByMe = support is not null, myVoice = support?.Voice == true, voiceSlots = slots,
            });
        }).RequireRateLimiting(PublicEndpoints.Policy);

        // Le proposte che ho sostenuto: solo la mia voce e lo stato, mai chi ha proposto né gli altri.
        app.MapGet("/v1/me/supports", async (HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var rows = await (from s in db.Supports.AsNoTracking()
                              join p in db.Proposals on s.ProposalId equals p.Id
                              join u in db.Units on p.UnitId equals u.Id
                              join pr in db.Projects on u.ProjectId equals pr.Id
                              where s.UserId == user.Id
                              orderby s.CreatedAt descending
                              select new { s.CreatedAt, s.RecordingId, p.Id, p.UnitId, UnitText = u.Text, Project = pr.Slug, p.LanguageCode, p.Text, p.Place, p.Status, p.RejectionReason }).ToListAsync(ct);
            var ids = rows.Select(r => r.Id).ToList();
            var superseded = await LastSupersededAsync(db, ids, ct);
            var recordingIds = rows.Where(r => r.RecordingId != null).Select(r => r.RecordingId!.Value).ToList();
            var voices = await db.Recordings.AsNoTracking().Where(r => recordingIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
            return Results.Ok(rows.Select(r =>
            {
                var voice = r.RecordingId is { } v ? voices.GetValueOrDefault(v) : null;
                return new
                {
                    proposalId = r.Id, unitId = r.UnitId, unitText = r.UnitText, project = r.Project, language = r.LanguageCode, text = r.Text, place = r.Place,
                    status = StatusOf(r.Status, superseded.GetValueOrDefault(r.Id), false), createdAt = r.CreatedAt,
                    voice = voice is null ? null : new
                    {
                        id = voice.Id, status = voice.Status.ToString().ToLowerInvariant(), seconds = voice.DurationMs / 1000.0,
                        reason = voice.Status is RecordingStatus.Rejected or RecordingStatus.Removed ? voice.Reason : null,
                    },
                };
            }));
        });

        app.MapGet("/v1/me/proposals", async (HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var mine = await (from p in db.Proposals.AsNoTracking()
                              join u in db.Units on p.UnitId equals u.Id
                              join pr in db.Projects on u.ProjectId equals pr.Id
                              where p.AuthorId == user.Id
                              orderby p.CreatedAt descending
                              select new
                              {
                                  p.Id, p.UnitId, UnitText = u.Text, u.Context, p.LanguageCode, p.Text, p.Status, p.RejectionReason,
                                  p.CreatedAt, p.AuthorNameHidden, p.Place, Project = pr.Slug, Added = u.AddedByPeople,
                                  Means = db.WordDetails.Where(d => d.ProposalId == p.Id).Select(d => d.Meaning).FirstOrDefault(),
                                  Supports = db.Supports.Count(s => s.ProposalId == p.Id),
                                  Corrected = db.Proposals.Where(c => c.OriginalProposalId == p.Id && c.Status == ProposalStatus.Approved)
                                      .Select(c => c.Text).FirstOrDefault(),
                                  CorrectedId = db.Proposals.Where(c => c.OriginalProposalId == p.Id && c.Status == ProposalStatus.Approved)
                                      .Select(c => (Guid?)c.Id).FirstOrDefault(),
                              }).ToListAsync(ct);
            // La voce mandata con ciascuna proposta, e quelle finite in una forma che c'era già.
            var ids = mine.Select(p => p.Id).ToList();
            var cards = await CourseView.ByUnitsAsync(db, mine.Where(p => p.Project == CourseProject.Slug).Select(p => p.UnitId), ct);
            var forms = await CourseView.FormsAsync(db, ids.Concat(mine.Where(p => p.CorrectedId != null).Select(p => p.CorrectedId!.Value)), ct);
            // Una voce sola per proposta: quella di chi l'ha proposta (le altre sono di chi la sostiene).
            var voices = (await db.Recordings.AsNoTracking().Where(r => ids.Contains(r.SubmittedProposalId) && r.AuthorId == user.Id).ToListAsync(ct))
                .GroupBy(r => r.SubmittedProposalId).ToDictionary(g => g.Key, g => g.OrderBy(r => r.CreatedAt).First());
            var superseded = await LastSupersededAsync(db, ids, ct);
            return Results.Ok(mine.Select(p =>
            {
                var context = PhraseProjects.Context(p.Project, p.Context);
                var voice = voices.GetValueOrDefault(p.Id);
                var added = p.Status == ProposalStatus.Superseded && voice is { Status: RecordingStatus.Approved or RecordingStatus.Removed };
                var card = cards.GetValueOrDefault(p.UnitId);
                return new
                {
                    // Una scheda con più forme: la scheda e le forme scritte (e quelle corrette, se un curatore le ha cambiate).
                    card = card is null ? null : CourseView.CardDto(card),
                    forms = CourseView.FormsDto(card, forms.GetValueOrDefault(p.Id)),
                    correctedForms = p.CorrectedId is { } cid ? CourseView.FormsDto(card, forms.GetValueOrDefault(cid)) : [],
                    id = p.Id, unitId = p.UnitId, project = p.Project, place = p.Place, added = p.Added, means = p.Means, unitText = p.UnitText, context, language = p.LanguageCode, text = p.Text,
                    status = p.Corrected != null ? "approved_corrected" : StatusOf(p.Status, superseded.GetValueOrDefault(p.Id), added),
                    correctedText = p.Corrected, rejectionReason = p.RejectionReason, createdAt = p.CreatedAt,
                    supports = p.Supports, nameHidden = p.AuthorNameHidden,
                    voice = voice is null ? null : new
                    {
                        id = voice.Id, status = voice.Status.ToString().ToLowerInvariant(), seconds = voice.DurationMs / 1000.0,
                        reason = voice.Status is RecordingStatus.Rejected or RecordingStatus.Removed ? voice.Reason : null,
                    },
                };
            }));
        });
    }

    /// <summary>Il motivo dell'ultima riga di storia «messa da parte» di ciascuna proposta (`copia:`, `unione:`, `voce:`, `scelta:`).</summary>
    private static async Task<Dictionary<Guid, string?>> LastSupersededAsync(LimbasDb db, List<Guid> ids, CancellationToken ct) =>
        (await db.ProposalEvents.AsNoTracking().Where(e => ids.Contains(e.ProposalId) && e.ToStatus == ProposalStatus.Superseded).OrderBy(e => e.At)
            .Select(e => new { e.ProposalId, e.Reason }).ToListAsync(ct)).GroupBy(e => e.ProposalId).ToDictionary(g => g.Key, g => g.Last().Reason);

    /// <summary>Lo stato che si mostra: una copia chiusa dal curatore è «duplicate», una unita ad altre è approvata come la scelta.</summary>
    private static string StatusOf(ProposalStatus status, string? supersededReason, bool added)
    {
        if (status == ProposalStatus.Superseded)
        {
            if (supersededReason?.StartsWith("copia:", StringComparison.Ordinal) == true) return "duplicate";
            if (supersededReason?.StartsWith("unione:", StringComparison.Ordinal) == true || added) return "approved";
        }
        return status.ToString().ToLowerInvariant();
    }

    /// <summary>
    /// Le categorie di un progetto per una lingua, già nell'ordine in cui si mostrano: prima quelle con frasi da tradurre, a cui mancano meno frasi (quelle già finite dopo), a parità l'ordine
    /// suggerito (`Priority`, più alta prima), poi il nome. Quelle definite ma senza frasi caricate escono in coda come «in arrivo» (`upcoming`),
    /// con `total` a 0 e le chiavi che hanno nell'app in `expected`. Un progetto senza categorie definite (le parole) le tiene in ordine alfabetico.
    /// </summary>
    internal static List<object> Sections(IReadOnlyList<(Guid Id, string? Section)> units, IReadOnlyList<ProjectSection> defined, HashSet<Guid> approved)
    {
        var byName = defined.ToDictionary(d => d.Name, StringComparer.Ordinal);
        var live = units.GroupBy(u => u.Section ?? "Altro")
            .Select(g =>
            {
                byName.TryGetValue(g.Key, out var d);
                var total = g.Count();
                var ok = g.Count(u => approved.Contains(u.Id));
                return new { name = g.Key, displayName = d?.DisplayName ?? g.Key, description = d?.Description, priority = d?.Priority ?? 0, total, approved = ok, missing = total - ok, upcoming = false, expected = (int?)null };
            });
        var ordered = defined.Count == 0
            ? live.OrderBy(x => x.name, StringComparer.Ordinal)
            : live.OrderBy(x => x.missing == 0 ? 1 : 0).ThenBy(x => x.missing).ThenByDescending(x => x.priority).ThenBy(x => x.name, StringComparer.Ordinal);
        var liveNames = units.Select(u => u.Section ?? "Altro").ToHashSet(StringComparer.Ordinal);
        var upcoming = defined.Where(d => !liveNames.Contains(d.Name)).OrderByDescending(d => d.Priority).ThenBy(d => d.Name, StringComparer.Ordinal)
            .Select(d => new { name = d.Name, displayName = d.DisplayName, description = d.Description, priority = d.Priority, total = 0, approved = 0, missing = 0, upcoming = true, expected = d.ExpectedCount });
        return ordered.Cast<object>().Concat(upcoming).ToList();
    }

    /// <summary>Una proposta controllata e pronta da scrivere.</summary>
    internal sealed record Draft(Guid UnitId, string Language, bool Variants, string Text, string? Place, IReadOnlyList<string> Warnings);

    /// <summary>I controlli che precedono ogni proposta: la frase esiste, la lingua è aperta, il limite orario. Restituisce frase, lingua e progetto.</summary>
    internal static async Task<(Unit?, Language?, Project?, IResult?)> Preflight(LimbasDb db, Guid id, string? language, User user, DateTimeOffset now, CancellationToken ct)
    {
        var unit = await db.Units.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.Active, ct);
        var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == (language ?? ""), ct);
        if (unit is null || lang is null) return (null, null, null, Results.NotFound(new { error = "not_found" }));
        var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == unit.ProjectId, ct);
        if (!lang.ListedIn(project)) return (null, null, null, Results.NotFound(new { error = "not_found" }));
        if (!lang.OpenIn(project)) return (null, null, null, Results.Json(new { error = "language_closed" }, statusCode: 403));

        if (await db.Proposals.CountAsync(p => p.AuthorId == user.Id && p.CreatedAt > now.AddHours(-1), ct) >= MaxProposalsPerHour)
            return (null, null, null, Results.Json(new { error = "too_many_requests" }, statusCode: 429));
        return (unit, lang, project, null);
    }

    /// <summary>«Dove si dice così»: facoltativo, e solo un comune dell'elenco; nei progetti senza varianti si ignora.</summary>
    internal static (string? Place, IResult? Refused) ResolvePlace(bool variants, string? comune, string? placeName)
    {
        var named = !string.IsNullOrWhiteSpace(comune) ? comune : placeName;
        if (!variants || string.IsNullOrWhiteSpace(named)) return (null, null);
        var place = Comuni.Find(named)?.Name;
        return place is null ? (null, Results.Json(new { error = "invalid_text", errors = new[] { "comune" } }, statusCode: 422)) : (place, null);
    }

    /// <summary>I controlli comuni a chi manda solo il testo e a chi manda anche la voce: frase, lingua, limite, grafia e paese.</summary>
    internal static async Task<(Draft?, IResult?)> Prepare(LimbasDb db, Guid id, string? language, string? text, string? comune, string? placeName,
        User user, DateTimeOffset now, CancellationToken ct)
    {
        var (unit, lang, project, refused) = await Preflight(db, id, language, user, now, ct);
        if (refused is not null) return (null, refused);

        // Un modo di dire vuole anche significato e fonte: si manda solo da POST /v1/sayings.
        if (project!.Slug == PhraseProjects.Sayings) return (null, Results.Json(new { error = "use_sayings" }, statusCode: 422));
        // Una scheda con più forme (verbo, nome, aggettivo) si compila da POST /v1/course/cards/{id}/proposals.
        var kind = project.Slug == CourseProject.Slug ? await CourseView.KindOfUnitAsync(db, unit!.Id, ct) : null;
        if (kind is not null && CourseRules.HasFields(kind)) return (null, Results.Json(new { error = "use_course" }, statusCode: 422));
        var variants = project.AllowsVariants;
        var check = CourseView.CheckText(project.Slug, kind, variants, unit!.Text, text ?? "");
        if (!check.Ok) return (null, Results.Json(new { error = "invalid_text", errors = check.Errors }, statusCode: 422));
        if (!variants && check.Normalized == TextRules.Normalize(unit.Text))
            return (null, Results.Json(new { error = "invalid_text", errors = new[] { "same_as_source" } }, statusCode: 422));

        var (place, bad) = ResolvePlace(variants, comune, placeName);
        if (bad is not null) return (null, bad);
        if (PlaceLanguage.Mismatch(place, lang!.Code) is { } mismatch) return (null, mismatch);
        return (new Draft(id, lang!.Code, variants, check.Normalized, place, check.Warnings), null);
    }

    /// <summary>La proposta in attesa e la sua prima riga di storia; salva chi chiama.</summary>
    internal static Proposal NewProposal(LimbasDb db, Draft draft, Guid author, DateTimeOffset now)
    {
        var proposal = new Proposal
        {
            Id = Guid.NewGuid(), UnitId = draft.UnitId, LanguageCode = draft.Language, Text = draft.Text, AuthorId = author,
            Origin = ProposalOrigin.User, Status = ProposalStatus.Pending, CreatedAt = now, Place = draft.Place, IsVariant = draft.Variants,
        };
        db.Proposals.Add(proposal);
        db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = proposal.Id, ToStatus = ProposalStatus.Pending, ActorId = author, At = now });
        return proposal;
    }

    /// <summary>La frase è attiva e il suo progetto accetta proposte in quella lingua.</summary>
    internal static async Task<bool> OpenFor(LimbasDb db, Guid unitId, string language, CancellationToken ct)
    {
        var project = await (from u in db.Units.AsNoTracking()
                             join p in db.Projects on u.ProjectId equals p.Id
                             where u.Id == unitId && u.Active
                             select p).SingleOrDefaultAsync(ct);
        if (project is null) return false;
        var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == language, ct);
        return lang is not null && lang.OpenIn(project);
    }

    /// <summary>Scrivere richiede un profilo completo (soprannome e consenso).</summary>
    internal static async Task<(User?, IResult?)> CompleteUser(HttpContext ctx, AuthService auth)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401));
        if (user.ConsentAt is null || string.IsNullOrEmpty(user.Nickname))
            return (null, Results.Json(new { error = "profile_incomplete" }, statusCode: 403));
        return (user, null);
    }
}
