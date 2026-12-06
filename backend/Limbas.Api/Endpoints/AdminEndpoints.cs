// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Amministratore: assegna i curatori e sospende gli account (piano §4). Il primo si crea da `Admin:Email`.</summary>
public static class AdminEndpoints
{
    public record CuratorRequest(string? Email, string? Language);
    public record SuspendRequest(bool Suspended);

    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/admin/curators", async (HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            var list = await (from c in db.Curators.AsNoTracking() join u in db.Users on c.UserId equals u.Id
                              orderby c.LanguageCode, u.Email
                              select new { userId = u.Id, email = u.Email, nickname = u.Nickname, language = c.LanguageCode }).ToListAsync(ct);
            var languages = await db.Languages.AsNoTracking().OrderBy(l => l.Name).Select(l => new { code = l.Code, name = l.Name, open = l.OpenForProposals }).ToListAsync(ct);
            return Results.Ok(new { curators = list, languages });
        });

        app.MapPost("/v1/admin/curators", async (CuratorRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (_, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            var email = AuthService.NormalizeEmail(req.Email);
            if (email is null) return Results.Json(new { error = "invalid_email" }, statusCode: 400);
            if (!await db.Languages.AnyAsync(l => l.Code == (req.Language ?? ""), ct)) return Results.NotFound(new { error = "language_not_found" });

            // Se la persona non è ancora iscritta si prepara l'account: entrerà con il suo link.
            var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == email, ct);
            if (user is null)
            {
                user = new User { Id = Guid.NewGuid(), Email = email, CreatedAt = clock.GetUtcNow(), EmailConfirmedAt = clock.GetUtcNow() };
                db.Users.Add(user);
            }
            if (!await db.Curators.AnyAsync(c => c.UserId == user.Id && c.LanguageCode == req.Language, ct))
                db.Curators.Add(new Curator { UserId = user.Id, LanguageCode = req.Language! });
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateException) { /* due richieste insieme */ }
            return Results.NoContent();
        });

        app.MapDelete("/v1/admin/curators/{userId:guid}/{language}", async (Guid userId, string language, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            await db.Curators.Where(c => c.UserId == userId && c.LanguageCode == language).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        app.MapGet("/v1/admin/users", async (string? q, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            var search = (q ?? "").Trim().ToLowerInvariant();
            var users = await db.Users.AsNoTracking()
                .Where(u => search == "" || u.NormalizedEmail!.Contains(search) || (u.Nickname != null && u.Nickname.ToLower().Contains(search)))
                .OrderByDescending(u => u.CreatedAt).Take(50)
                .Select(u => new { id = u.Id, email = u.Email, nickname = u.Nickname, suspended = u.IsSuspended, admin = u.IsAdmin, createdAt = u.CreatedAt }).ToListAsync(ct);
            return Results.Ok(users);
        });

        app.MapPost("/v1/admin/users/{id:guid}/suspend", async (Guid id, SuspendRequest req, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (me, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            if (me!.Id == id) return Results.Json(new { error = "not_yourself" }, statusCode: 409);
            var changed = await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, req.Suspended), ct);
            if (changed == 0) return Results.NotFound(new { error = "not_found" });
            if (req.Suspended) await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync(ct);      // esce subito
            return Results.NoContent();
        });
    }

    private static async Task<(User?, IResult?)> Admin(HttpContext ctx, AuthService auth)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401));
        if (!user.IsAdmin) return (null, Results.Json(new { error = "not_admin" }, statusCode: 403));
        return (user, null);
    }
}
