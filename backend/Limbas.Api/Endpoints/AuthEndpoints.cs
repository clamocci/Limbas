// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

public static class AuthEndpoints
{
    public const string TermsVersion = "2026-12-06-bozza";     // il testo vero è da scrivere (A5)

    public record LinkRequest(string? Email, string? Next = null);
    public record ConfirmRequest(string? Token);
    public record ProfileRequest(string? Nickname, bool ShowName, bool AcceptTerms, bool Over14);

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/auth/link", async (LinkRequest req, AuthService auth, CancellationToken ct) =>
        {
            var email = AuthService.NormalizeEmail(req.Email);
            if (email is null) return Results.Json(new { error = "invalid_email" }, statusCode: 400);
            await auth.RequestLinkAsync(email, ct, req.Next);
            return Results.Accepted(value: new { status = "sent" });      // sempre uguale, l'email esista o no
        }).RequireRateLimiting("auth-link");

        app.MapPost("/v1/auth/confirm", async (ConfirmRequest req, HttpContext ctx, AuthService auth, CancellationToken ct) =>
        {
            var res = await auth.ConfirmAsync(req.Token ?? "", ct);
            if (res is null) return Results.Json(new { error = "invalid_or_expired" }, statusCode: 400);
            SessionCookie.Set(ctx, res.Value.Session);
            return Results.Ok(Me(res.Value.User, []));
        }).RequireRateLimiting("auth-link");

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
            if (nick.IndexOfAny(['<', '>', '{', '}', '&', '"']) >= 0) errors.Add("nickname_chars");
            var first = user.ConsentAt is null;
            if (first && !req.AcceptTerms) errors.Add("terms_required");
            if (first && !req.Over14) errors.Add("age_required");
            if (errors.Count > 0) return Results.Json(new { error = "invalid_profile", errors }, statusCode: 422);

            var tracked = await db.Users.SingleAsync(u => u.Id == user.Id, ct);
            tracked.Nickname = nick;
            tracked.ShowName = req.ShowName;
            if (first) { tracked.ConsentVersion = TermsVersion; tracked.ConsentAt = clock.GetUtcNow(); }
            await db.SaveChangesAsync(ct);
            return Results.Ok(Me(tracked, await CuratorLanguages(db, tracked, ct)));
        });

        // Chi cancella l'account diventa anonimo; le frasi approvate restano.
        app.MapDelete("/v1/me", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, Limbas.Infrastructure.Audio.AudioStore store, Limbas.Infrastructure.Images.AvatarStore avatars, CancellationToken ct) =>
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
            var pending = await db.Proposals.Where(p => p.AuthorId == user.Id && p.Status == ProposalStatus.Pending).Select(p => p.Id).ToListAsync(ct);
            await db.Proposals.Where(p => pending.Contains(p.Id) && p.Status == ProposalStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Withdrawn), ct);
            var now = clock.GetUtcNow();
            db.ProposalEvents.AddRange(pending.Select(id => new ProposalEvent
                { Id = Guid.NewGuid(), ProposalId = id, FromStatus = ProposalStatus.Pending, ToStatus = ProposalStatus.Withdrawn, ActorId = user.Id, At = now }));
            // Le segnalazioni restano, senza le parole scritte da chi se ne va.
            await db.Reports.Where(r => r.ReporterId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Note, (string?)null), ct);
            // Le voci in attesa se ne vanno col file; quelle approvate restano nell'archivio, senza il nome.
            var voices = await db.Recordings.Where(r => r.AuthorId == user.Id && r.Status == RecordingStatus.Pending).ToListAsync(ct);
            var files = voices.Select(r => r.FileName).ToList();
            foreach (var r in voices) { r.Status = RecordingStatus.Withdrawn; r.DecidedAt = now; r.FileName = null; }
            await db.SaveChangesAsync(ct);
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Email, $"anonimo-{user.Id:N}@anonimo.invalid")
                .SetProperty(u => u.Nickname, (string?)null)
                .SetProperty(u => u.ShowName, false)
                .SetProperty(u => u.AvatarFile, (string?)null)
                .SetProperty(u => u.IsAdmin, false), ct);
            await tx.CommitAsync(ct);
            foreach (var file in files) store.Delete(file);
            avatars.Delete(avatarFile);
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
        profileComplete = u.ConsentAt != null && !string.IsNullOrEmpty(u.Nickname),
        isAdmin = u.IsAdmin,
        curatorLanguages,
    };
}
