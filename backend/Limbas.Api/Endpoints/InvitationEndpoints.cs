// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Curatori su invito (R3): l'amministratore invita un'email, la persona entra e accetta insieme alle regole.
/// Finché non accetta non è curatore; invitare non crea nessun account.
/// </summary>
public static class InvitationEndpoints
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    /// <summary>Il testo delle regole del curatore è una bozza, da approvare.</summary>
    public const string RulesVersion = "2026-12-07-voci-bozza";

    public record InviteRequest(string? Email, string? Language);
    public record AcceptRequest(bool AcceptRules);

    public static void MapInvitations(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/admin/invitations", async (InviteRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock,
            IEmailSender mail, IConfiguration config, ILoggerFactory logs, CancellationToken ct) =>
        {
            var (me, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var email = AuthService.NormalizeEmail(req.Email);
            if (email is null) return Results.Json(new { error = "invalid_email" }, statusCode: 400);
            var language = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == (req.Language ?? ""), ct);
            if (language is null) return Results.NotFound(new { error = "language_not_found" });
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedEmail == email, ct);
            if (user is not null && await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == language.Code, ct))
                return Results.Json(new { error = "already_curator" }, statusCode: 409);
            if (user?.IsSuspended == true) return Results.Json(new { error = "user_suspended" }, statusCode: 409);

            // Un invito ancora aperto per la stessa persona e lingua si rinnova invece di raddoppiare.
            var now = clock.GetUtcNow();
            var invitation = await db.CuratorInvitations.SingleOrDefaultAsync(
                i => i.Email == email && i.LanguageCode == language.Code && i.AcceptedAt == null && i.WithdrawnAt == null, ct);
            if (invitation is null)
            {
                invitation = new CuratorInvitation { Id = Guid.NewGuid(), Email = email, LanguageCode = language.Code };
                db.CuratorInvitations.Add(invitation);
            }
            invitation.InvitedById = me!.Id;
            invitation.CreatedAt = now;
            invitation.ExpiresAt = now.Add(Lifetime);
            db.Record(now, me.Id, StaffActionKinds.CuratorInvited, user?.Id, language.Code, invitation: invitation.Id);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Results.NoContent(); }       // due richieste insieme: l'invito c'è già

            var baseUrl = (config["Web:BaseUrl"] ?? "http://limbas.localhost").TrimEnd('/');
            var article = "aeiou".Contains(char.ToLowerInvariant(language.Name[0])) ? "l'" : "il ";
            var sent = false;
            try
            {
                sent = await mail.SendAsync(email, $"Ti invitano a curare {article}{language.Name} su Limbas",
                    $"Ciao,\n\nchi amministra Limbas ti invita a curare {article}{language.Name}.\n" +
                    $"Per leggere le regole del curatore e accettare apri questo link (vale {Lifetime.Days} giorni):\n\n" +
                    $"{baseUrl}/invito/?id={invitation.Id}\n\n" +
                    "Se non ti interessa, ignora questo messaggio: finché non accetti non cambia niente.\n", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logs.CreateLogger("Invitations").LogError(ex, "Invio dell'invito {InvitationId} non riuscito", invitation.Id);
            }
            if (sent) return Results.NoContent();
            logs.CreateLogger("Invitations").LogError("Invito {InvitationId} salvato ma email non partita", invitation.Id);
            return Results.Json(new { error = "mail_failed" }, statusCode: 502);
        });

        app.MapPost("/v1/admin/invitations/{id:guid}/withdraw", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (me, error) = await AdminEndpoints.Admin(ctx, auth);
            if (error is not null) return error;
            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await db.CuratorInvitations.Where(i => i.Id == id && i.AcceptedAt == null && i.WithdrawnAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.WithdrawnAt, now), ct) == 0)
                return Results.NotFound(new { error = "not_found" });
            var language = await db.CuratorInvitations.Where(i => i.Id == id).Select(i => i.LanguageCode).SingleAsync(ct);
            db.Record(now, me!.Id, StaffActionKinds.InvitationWithdrawn, language: language, invitation: id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        // L'invito lo legge solo chi è entrato con l'email invitata: per gli altri non esiste.
        app.MapGet("/v1/invitations/{id:guid}", async (Guid id, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var invitation = await Mine(db, user, id, ct);
            if (invitation is null) return Results.NotFound(new { error = "not_found" });
            return Results.Ok(new
            {
                language = invitation.LanguageCode,
                state = State(invitation, clock.GetUtcNow()),
                profileComplete = Complete(user),
            });
        });

        app.MapPost("/v1/invitations/{id:guid}/accept", async (Guid id, AcceptRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            var invitation = await Mine(db, user, id, ct);
            if (invitation is null) return Results.NotFound(new { error = "not_found" });
            if (!Complete(user)) return Results.Json(new { error = "profile_incomplete" }, statusCode: 403);
            if (!req.AcceptRules) return Results.Json(new { error = "rules_required" }, statusCode: 422);

            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Si accetta una volta sola, e non dopo il ritiro o la scadenza: lo decide il database, in un colpo.
            if (await db.CuratorInvitations.Where(i => i.Id == id && i.AcceptedAt == null && i.WithdrawnAt == null && i.ExpiresAt > now)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, now).SetProperty(i => i.AcceptedById, user.Id), ct) == 0)
            {
                var fresh = await db.CuratorInvitations.AsNoTracking().SingleAsync(i => i.Id == id, ct);
                return Results.Json(new { error = State(fresh, now) }, statusCode: 409);
            }
            if (!await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == invitation.LanguageCode, ct))
                db.Curators.Add(new Curator
                {
                    UserId = user.Id, LanguageCode = invitation.LanguageCode, CreatedAt = now,
                    InvitedById = invitation.InvitedById, RulesVersion = RulesVersion,
                });
            db.Record(now, user.Id, StaffActionKinds.InvitationAccepted, user.Id, invitation.LanguageCode, invitation: id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        // «Puoi lasciare il ruolo quando vuoi, dal tuo profilo.»
        app.MapDelete("/v1/me/curator/{language}", async (string language, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await db.Curators.Where(c => c.UserId == user.Id && c.LanguageCode == language).ExecuteDeleteAsync(ct) == 0)
                return Results.NotFound(new { error = "not_found" });
            db.Record(clock.GetUtcNow(), user.Id, StaffActionKinds.CuratorLeft, user.Id, language);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });
    }

    private static bool Complete(User u) => u.ConsentAt is not null && !string.IsNullOrEmpty(u.Nickname);

    private static async Task<CuratorInvitation?> Mine(LimbasDb db, User user, Guid id, CancellationToken ct)
    {
        var email = AuthService.NormalizeEmail(user.Email);
        return await db.CuratorInvitations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id && i.Email == email, ct);
    }

    private static string State(CuratorInvitation i, DateTimeOffset now) =>
        i.AcceptedAt is not null ? "accepted" : i.WithdrawnAt is not null ? "withdrawn" : i.ExpiresAt <= now ? "expired" : "pending";
}
