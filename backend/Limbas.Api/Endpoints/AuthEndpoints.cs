// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

public static class AuthEndpoints
{
    public const string TermsVersion = "2026-12-06-bozza";     // il testo vero è da scrivere (A5)

    public record RegisterRequest(string? Email, string? Username, string? Password, bool AcceptTerms, bool Over14, string? Next = null);
    public record LoginRequest(string? Identifier, string? Password);
    public record ConfirmRequest(string? Token, string? Password = null);
    public record ForgotRequest(string? Email);
    public record ResetRequest(string? Token, string? Password);
    public record ChangePasswordRequest(string? Current, string? New);
    public record ProfileRequest(string? Nickname, bool ShowName, bool AcceptTerms, bool Over14, string? Username = null);

    /// <summary>Limite per IP sull'accesso con password: più ampio di quello delle email, perché non manda niente a nessuno.</summary>
    public const string LoginPolicy = "auth-login";

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        // Registrazione: crea l'account non confermato e manda il link. Risposta uguale che l'indirizzo esistesse o no.
        app.MapPost("/v1/auth/register", async (RegisterRequest req, HttpContext ctx, AuthService auth, MailBudget budget, CancellationToken ct) =>
        {
            var email = AuthService.NormalizeEmail(req.Email);
            if (email is null) return Results.Json(new { error = "invalid_email" }, statusCode: 400);
            var username = CredentialRules.NormalizeUsername(req.Username);
            var errors = new List<string>();
            if (username is null) errors.Add("username_invalid");
            if (CredentialRules.CheckPassword(req.Password, username, email) is { } problem) errors.Add(problem);
            if (!req.AcceptTerms) errors.Add("terms_required");
            if (!req.Over14) errors.Add("age_required");
            if (errors.Count > 0) return Results.Json(new { error = "invalid_registration", errors }, statusCode: 422);
            // Tetti sulla posta, per client e di tutti (quello per destinatario, con risposta neutra, sta in AuthService).
            if (!budget.TryRegistration(ClientKey.Of(ctx))) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            var res = await auth.RegisterAsync(email, username!, req.Password!, TermsVersion, ct, req.Next);
            return res == AuthService.RegisterResult.UsernameTaken
                ? Results.Json(new { error = "username_taken" }, statusCode: 409)
                : Results.Accepted(value: new { status = "sent" });
        }).RequireRateLimiting("auth-link");

        // Un solo errore per tutto: utente sconosciuto, password sbagliata, account non confermato, sospeso o fermo per i troppi tentativi.
        app.MapPost("/v1/auth/login", async (LoginRequest req, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var res = await auth.LoginAsync(req.Identifier, req.Password, ClientKey.Of(ctx), ct);
            if (res is null) return Results.Json(new { error = "invalid_credentials" }, statusCode: 401);
            SessionCookie.Set(ctx, res.Value.Session);
            return Results.Ok(Me(res.Value.User, await CuratorLanguages(db, res.Value.User, ct)));
        }).RequireRateLimiting(LoginPolicy);

        // Il link di conferma: una volta sola, serve la password scelta alla registrazione e NON apre una sessione (si entra da «Entra»).
        // Un link di un altro scopo non vale; con la password sbagliata il link resta valido.
        app.MapPost("/v1/auth/confirm", async (ConfirmRequest req, AuthService auth, CancellationToken ct) =>
        {
            return await auth.ConfirmEmailAsync(req.Token ?? "", req.Password, ct) switch
            {
                AuthService.ConfirmResult.Confirmed => Results.Ok(new { status = "confirmed" }),
                AuthService.ConfirmResult.WrongPassword => Results.Json(new { error = "wrong_password" }, statusCode: 403),
                _ => Results.Json(new { error = "invalid_or_expired" }, statusCode: 400),
            };
        }).RequireRateLimiting("auth-link");

        // «Password dimenticata» e «Imposta la password»: sempre la stessa risposta.
        app.MapPost("/v1/auth/password/forgot", (ForgotRequest req, PasswordResetQueue queue) =>
        {
            var email = AuthService.NormalizeEmail(req.Email);
            if (email is null) return Results.Json(new { error = "invalid_email" }, statusCode: 400);
            queue.Enqueue(email);
            return Results.Accepted(value: new { status = "sent" });
        }).RequireRateLimiting("auth-link");

        app.MapPost("/v1/auth/password/reset", async (ResetRequest req, AuthService auth, CancellationToken ct) =>
        {
            var problem = await auth.ResetPasswordAsync(req.Token ?? "", req.Password ?? "", ct);
            return problem switch
            {
                null => Results.NoContent(),
                "invalid_or_expired" => Results.Json(new { error = problem }, statusCode: 400),
                _ => Results.Json(new { error = "invalid_password", errors = new[] { problem } }, statusCode: 422),
            };
        }).RequireRateLimiting("auth-link");

        app.MapPost("/v1/me/password", async (ChangePasswordRequest req, HttpContext ctx, AuthService auth, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var problem = await auth.ChangePasswordAsync(user, req.Current, req.New, SessionCookie.Read(ctx), ClientKey.Of(ctx), ct);
            return problem switch
            {
                null => Results.NoContent(),
                "wrong_password" => Results.Json(new { error = problem }, statusCode: 403),
                "no_password" => Results.Json(new { error = problem }, statusCode: 409),
                _ => Results.Json(new { error = "invalid_password", errors = new[] { problem } }, statusCode: 422),
            };
        }).RequireRateLimiting(LoginPolicy);

        app.MapPost("/v1/auth/logout", async (HttpContext ctx, AuthService auth, CancellationToken ct) =>
        {
            await auth.LogoutAsync(SessionCookie.Read(ctx), ct);
            SessionCookie.Clear(ctx);
            return Results.NoContent();
        });

        app.MapGet("/v1/me", async (HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            return Results.Ok(Me(user, await CuratorLanguages(db, user, ct)));
        });

        app.MapPut("/v1/me", async (ProfileRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);

            var nick = (req.Nickname ?? "").Trim();
            var errors = new List<string>();
            if (nick.Length is < 2 or > 40) errors.Add("nickname_length");
            if (nick.IndexOfAny(['<', '>', '{', '}', '&', '"']) >= 0 || nick.Any(char.IsControl) || TextRules.HasHidden(nick)) errors.Add("nickname_chars");
            var first = user.ConsentAt is null;
            if (first && !req.AcceptTerms) errors.Add("terms_required");
            if (first && !req.Over14) errors.Add("age_required");
            // Lo username si sceglie una volta sola (chi si è registrato ce l'ha già); chi entra con un account esterno può sceglierlo dal profilo, se vuole una password.
            string? username = null;
            if (!string.IsNullOrWhiteSpace(req.Username))
            {
                username = CredentialRules.NormalizeUsername(req.Username);
                if (username is null) errors.Add("username_invalid");
                else if (user.Username is not null && user.Username != username) errors.Add("username_fixed");
            }
            if (errors.Count > 0) return Results.Json(new { error = "invalid_profile", errors }, statusCode: 422);

            var tracked = await db.Users.SingleAsync(u => u.Id == user.Id, ct);
            tracked.Nickname = nick;
            tracked.ShowName = req.ShowName;
            if (first) { tracked.ConsentVersion = TermsVersion; tracked.ConsentAt = clock.GetUtcNow(); }
            if (username is not null && tracked.Username is null) tracked.Username = username;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)      // lo username è di un altro (corsa fra due richieste)
            {
                return Results.Json(new { error = "invalid_profile", errors = new[] { "username_taken" } }, statusCode: 422);
            }
            return Results.Ok(Me(tracked, await CuratorLanguages(db, tracked, ct)));
        });

        // Chi cancella l'account diventa anonimo; le frasi approvate restano (senza autore), le sue registrazioni vocali no: si cancellano col file.
        app.MapDelete("/v1/me", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, Limbas.Infrastructure.Audio.AudioStore store, Limbas.Infrastructure.Images.AvatarStore avatars,
            Microsoft.Extensions.Caching.Memory.IMemoryCache cache, LoginThrottle throttle, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // La riga si blocca subito: un invio di immagine in corso aspetta e poi trova l'account già anonimo.
            var avatarFile = (await AvatarEndpoints.LockAsync(db, user.Id, ct))?.AvatarFile;
            await db.ExternalLogins.Where(l => l.UserId == user.Id).ExecuteDeleteAsync(ct);
            await db.Sessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
            await db.LoginTokens.Where(t => t.UserId == user.Id).ExecuteDeleteAsync(ct);
            await db.Supports.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
            await db.Skips.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
            var curated = await db.Curators.Where(c => c.UserId == user.Id).Select(c => c.LanguageCode).ToListAsync(ct);
            foreach (var language in curated)
                db.Record(clock.GetUtcNow(), user.Id, StaffActionKinds.CuratorLeft, user.Id, language, reason: "Ha cancellato il suo account.");
            await db.Curators.Where(c => c.UserId == user.Id).ExecuteDeleteAsync(ct);
            if (user.IsAdmin)
                db.Record(clock.GetUtcNow(), user.Id, StaffActionKinds.AdminLeft, user.Id, reason: "Ha cancellato il suo account.");
            // Gli inviti non tengono l'email di chi se ne va, e quelli aperti si chiudono.
            var address = AuthService.NormalizeEmail(user.Email);
            var gone = $"anonimo-{user.Id:N}@anonimo.invalid";
            var closedAt = clock.GetUtcNow();
            await db.CuratorInvitations.Where(i => (i.Email == address || i.AcceptedById == user.Id) && i.AcceptedAt == null && i.WithdrawnAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.WithdrawnAt, closedAt), ct);
            await db.CuratorInvitations.Where(i => i.Email == address || i.AcceptedById == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Email, gone), ct);
            // Le proposte in attesa si ritirano; chi le sosteneva eredita la prima (con la sua voce).
            var now = clock.GetUtcNow();
            var pending = await db.Proposals.Where(p => p.AuthorId == user.Id && p.Status == ProposalStatus.Pending).OrderBy(p => p.CreatedAt).Select(p => p.Id).ToListAsync(ct);
            var withdrawnFiles = new List<string?>();
            try
            {
                foreach (var proposalId in pending) withdrawnFiles.AddRange(await Limbas.Api.Endpoints.ProposalHandover.WithdrawAsync(db, proposalId, user.Id, now, ct) ?? []);
            }
            catch (DbUpdateConcurrencyException) { return Results.Json(new { error = "try_again" }, statusCode: 409); }      // la transazione si annulla: niente a metà
            // Le segnalazioni restano, senza le parole scritte da chi se ne va.
            await db.Reports.Where(r => r.ReporterId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Note, (string?)null), ct);
            await db.CultureReports.Where(r => r.ReporterId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Note, (string?)null), ct);
            // I contributi di «Cultura»: quelli in attesa si ritirano, quelli decisi restano senza il nome (né la parola «nipote») di chi li ha inseriti.
            await db.CultureItems.Where(i => i.SubmittedBy == user.Id && i.Status == CultureStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, CultureStatus.Withdrawn).SetProperty(i => i.Active, false).SetProperty(i => i.DecidedAt, now).SetProperty(i => i.UpdatedAt, now), ct);
            await db.CultureItems.Where(i => i.SubmittedBy == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.SubmittedBy, (Guid?)null).SetProperty(i => i.RelationWord, (string?)null), ct);
            // La voce è un dato personale: tutte le registrazioni di chi se ne va (anche le approvate) si tolgono col file. I testi restano, senza autore.
            var voices = await db.Recordings.Where(r => r.AuthorId == user.Id && (r.Status == RecordingStatus.Pending || r.Status == RecordingStatus.Approved || ((r.Status == RecordingStatus.Rejected || r.Status == RecordingStatus.Removed) && r.FileName != null))).ToListAsync(ct);   // la rifiutata e la tolta da un curatore tengono il file per un po'
            // Lo stesso per le letture delle poesie: in attesa si ritirano, approvate si tolgono, i file si cancellano tutti.
            var readings = await db.CultureReadings.Where(r => r.AuthorId == user.Id && (r.Status == RecordingStatus.Pending || r.Status == RecordingStatus.Approved || r.FileName != null)).ToListAsync(ct);
            var files = voices.Select(r => r.FileName).Concat(readings.Select(r => r.FileName)).Concat(withdrawnFiles).ToList();
            foreach (var r in readings)
            {
                r.FileName = null;
                if (r.Status == RecordingStatus.Removed) continue;      // già tolta: restano il motivo e la data di chi l'ha tolta
                r.Status = r.Status == RecordingStatus.Approved ? RecordingStatus.Removed : RecordingStatus.Withdrawn;
                r.Reason = "Ha cancellato il suo account.";
                r.DecidedAt = now;
            }
            foreach (var r in voices)
            {
                r.FileName = null;
                if (r.Status == RecordingStatus.Removed) continue;      // già tolta: restano il motivo e la data di chi l'ha tolta
                r.Status = r.Status == RecordingStatus.Approved ? RecordingStatus.Removed : RecordingStatus.Withdrawn;
                r.Reason = "Ha cancellato il suo account.";
                r.DecidedAt = now;
            }
            await db.SaveChangesAsync(ct);
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Email, $"anonimo-{user.Id:N}@anonimo.invalid")
                .SetProperty(u => u.Nickname, (string?)null)
                .SetProperty(u => u.ShowName, false)
                .SetProperty(u => u.AvatarFile, (string?)null)
                .SetProperty(u => u.IsAdmin, false)
                .SetProperty(u => u.Username, (string?)null)
                .SetProperty(u => u.PasswordHash, (string?)null)
                .SetProperty(u => u.PasswordChangedAt, (DateTimeOffset?)null)
                .SetProperty(u => u.FailedLoginCount, 0)
                .SetProperty(u => u.FailedLoginWindowStart, (DateTimeOffset?)null)
                .SetProperty(u => u.LockedUntil, (DateTimeOffset?)null), ct);
            await tx.CommitAsync(ct);
            throttle.Forget(user.Id);
            foreach (var file in files) store.Delete(file);
            avatars.Delete(avatarFile);
            CultureEndpoints.Forget(cache, clock);
            PublicEndpoints.Forget(cache, clock.GetUtcNow());
            SessionCookie.Clear(ctx);
            return Results.NoContent();
        });
    }

    private static async Task<string[]> CuratorLanguages(LimbasDb db, User u, CancellationToken ct) =>
        await db.Curators.Where(c => c.UserId == u.Id).Select(c => c.LanguageCode).OrderBy(c => c).ToArrayAsync(ct);

    public static object Me(User u, string[] curatorLanguages) => new
    {
        email = u.Email,
        nickname = u.Nickname,
        showName = u.ShowName,
        avatar = u.AvatarFile,
        username = u.Username,
        hasPassword = u.PasswordHash != null,
        consentGiven = u.ConsentAt != null,
        profileComplete = u.ConsentAt != null && !string.IsNullOrEmpty(u.Nickname),
        isAdmin = u.IsAdmin,
        curatorLanguages,
    };
}
