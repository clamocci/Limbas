// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>Amministratore: curatori (gli inviti sono in <see cref="InvitationEndpoints"/>), persone, registro dello staff. Il primo si crea da `Admin:Email`.</summary>
public static class AdminEndpoints
{
    public const int RegisterPage = 30;
    public const int ReasonMax = 500;

    public record ReasonRequest(string? Reason);
    public record SuspendRequest(bool Suspended, string? Reason = null);

    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        // Le lingue (curatori, attese, la proposta più vecchia) e i curatori, una riga per persona e lingua.
        app.MapGet("/v1/admin/curators", async (HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (_, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            var rows = await (from c in db.Curators.AsNoTracking() join u in db.Users on c.UserId equals u.Id
                              orderby c.CreatedAt, u.Email, c.LanguageCode
                              select new { u.Id, u.Email, u.Nickname, u.IsSuspended, c.LanguageCode, c.CreatedAt, c.InvitedById, c.RulesVersion }).ToListAsync(ct);
            var names = await Names(db, rows.Where(r => r.InvitedById != null).Select(r => r.InvitedById!.Value), ct);
            var pending = await db.Proposals.AsNoTracking()
                .Where(p => p.Status == ProposalStatus.Pending && db.Units.Any(u => u.Id == p.UnitId && u.Active))
                .GroupBy(p => p.LanguageCode)
                .Select(g => new { Code = g.Key, Count = g.Count(), Oldest = g.Min(p => p.CreatedAt) }).ToDictionaryAsync(g => g.Code, ct);
            var languages = await db.Languages.AsNoTracking().OrderBy(l => l.Name).ToListAsync(ct);
            // Le segnalazioni aperte per lingua, contate per bersaglio come nella coda.
            var reported = (await (from r in db.Reports.AsNoTracking() join p in db.Proposals on r.ProposalId equals p.Id
                                   where r.ClosedAt == null select new { p.LanguageCode, r.ProposalId, r.RecordingId }).Distinct().ToListAsync(ct))
                .GroupBy(x => x.LanguageCode).ToDictionary(g => g.Key, g => g.Count());
            var now = clock.GetUtcNow();
            var invitations = await db.CuratorInvitations.AsNoTracking()
                .Where(i => i.AcceptedAt == null && i.WithdrawnAt == null).OrderByDescending(i => i.CreatedAt)
                // Quelli scaduti restano in elenco, segnati: si possono rimandare o ritirare.
                .Select(i => new { id = i.Id, email = i.Email, language = i.LanguageCode, createdAt = i.CreatedAt, expiresAt = i.ExpiresAt, expired = i.ExpiresAt <= now })
                .ToListAsync(ct);
            return Results.Ok(new
            {
                invitations,
                curators = rows.Select(r => new
                {
                    userId = r.Id, email = r.Email, nickname = r.Nickname, suspended = r.IsSuspended, language = r.LanguageCode,
                    since = r.CreatedAt, invited = r.RulesVersion != null, invitedBy = r.InvitedById is { } by ? names.GetValueOrDefault(by) : null,
                }),
                languages = languages.Select(l => new
                {
                    code = l.Code, name = l.Name, open = l.OpenForProposals,
                    curators = rows.Count(r => r.LanguageCode == l.Code && !r.IsSuspended),
                    pending = pending.GetValueOrDefault(l.Code)?.Count ?? 0,
                    oldest = pending.GetValueOrDefault(l.Code)?.Oldest,
                    reports = reported.GetValueOrDefault(l.Code),
                }),
            });
        });

        // La revoca chiede un motivo, che resta nel registro.
        app.MapPost("/v1/admin/curators/{userId:guid}/{language}/remove", async (Guid userId, string language, ReasonRequest req,
            HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (me, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            if (Reason(req.Reason) is not { } reason) return Results.Json(new { error = "reason_required" }, statusCode: 400);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await db.Curators.Where(c => c.UserId == userId && c.LanguageCode == language).ExecuteDeleteAsync(ct) == 0)
                return Results.NotFound(new { error = "not_found" });
            db.Record(clock.GetUtcNow(), me!.Id, StaffActionKinds.CuratorRemoved, userId, language, reason: reason);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        app.MapGet("/v1/admin/users", async (string? q, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (me, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            var search = (q ?? "").Trim().ToLowerInvariant();
            var users = await db.Users.AsNoTracking()
                .Where(u => search == "" || u.NormalizedEmail!.Contains(search) || (u.Nickname != null && u.Nickname.ToLower().Contains(search)))
                .OrderByDescending(u => u.CreatedAt).Take(50)
                .Select(u => new { id = u.Id, email = u.Email, nickname = u.Nickname, suspended = u.IsSuspended, suspendedAt = u.SuspendedAt, admin = u.IsAdmin, createdAt = u.CreatedAt })
                .ToListAsync(ct);
            return Results.Ok(users);
        });

        app.MapPost("/v1/admin/users/{id:guid}/suspend", async (Guid id, SuspendRequest req, HttpContext ctx, AuthService auth, LimbasDb db, TimeProvider clock, CancellationToken ct) =>
        {
            var (me, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            if (me!.Id == id) return Results.Json(new { error = "not_yourself" }, statusCode: 409);
            var reason = Reason(req.Reason);
            if (req.Suspended && reason is null) return Results.Json(new { error = "reason_required" }, statusCode: 400);

            var now = clock.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            DateTimeOffset? since = req.Suspended ? now : null;
            // Solo un cambio vero finisce nel registro: ripetere non riscrive la data.
            var changed = await db.Users.Where(u => u.Id == id && u.IsSuspended != req.Suspended)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, req.Suspended).SetProperty(u => u.SuspendedAt, since), ct);
            if (changed == 0)
                return await db.Users.AnyAsync(u => u.Id == id, ct) ? Results.NoContent() : Results.NotFound(new { error = "not_found" });
            if (req.Suspended) await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync(ct);      // esce subito
            db.Record(now, me.Id, req.Suspended ? StaffActionKinds.UserSuspended : StaffActionKinds.UserReinstated, id, reason: reason);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Results.NoContent();
        });

        // Il registro dello staff, dal più recente: solo per chi amministra.
        app.MapGet("/v1/admin/register", async (string? filter, int? skip, HttpContext ctx, AuthService auth, LimbasDb db, CancellationToken ct) =>
        {
            var (_, error) = await Admin(ctx, auth);
            if (error is not null) return error;
            var query = db.StaffActions.AsNoTracking();
            string[]? kinds = filter switch
            {
                "curators" => [StaffActionKinds.CuratorAdded, StaffActionKinds.CuratorRemoved, StaffActionKinds.CuratorLeft,
                    StaffActionKinds.CuratorInvited, StaffActionKinds.InvitationWithdrawn, StaffActionKinds.InvitationAccepted],
                "suspensions" => [StaffActionKinds.UserSuspended, StaffActionKinds.UserReinstated],
                "removals" => [StaffActionKinds.VoiceRemoved, StaffActionKinds.FormRemoved, StaffActionKinds.PhraseRemoved, StaffActionKinds.WordRemoved, StaffActionKinds.PermissionRemoved, StaffActionKinds.CultureRemoved],
                "reports" => [StaffActionKinds.ReportsClosed, StaffActionKinds.CultureReportsClosed, StaffActionKinds.CultureCorrected],
                "listens" => [StaffActionKinds.VoiceListened],
                _ => null,
            };
            if (kinds is not null) query = query.Where(a => kinds.Contains(a.Kind));
            var rows = await query.OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
                .Skip(Math.Max(0, skip ?? 0)).Take(RegisterPage + 1).ToListAsync(ct);
            var names = await Names(db, rows.Select(r => r.ActorId).Concat(rows.Where(r => r.TargetUserId != null).Select(r => r.TargetUserId!.Value)), ct);
            var languages = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
            var invitationIds = rows.Where(r => r.InvitationId != null).Select(r => r.InvitationId!.Value).Distinct().ToList();
            var invited = await db.CuratorInvitations.AsNoTracking().Where(i => invitationIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Email, ct);
            return Results.Ok(new
            {
                items = rows.Take(RegisterPage).Select(a => new
                {
                    at = a.At, kind = a.Kind, actor = names.GetValueOrDefault(a.ActorId) ?? Gone,
                    target = a.TargetUserId is { } t ? names.GetValueOrDefault(t) ?? Gone
                        : a.InvitationId is { } i && invited.TryGetValue(i, out var address) ? (Anonymous(address) ? Gone : address) : null,
                    language = a.LanguageCode, languageName = a.LanguageCode is { } l ? languages.GetValueOrDefault(l, l) : null,
                    detail = a.Detail, reason = a.Reason,
                }),
                more = rows.Count > RegisterPage,
            });
        });
    }

    private const string Gone = "una persona cancellata";

    /// <summary>Come lo staff chiama le persone: il soprannome, o l'email se non l'hanno ancora; chi ha cancellato l'account resta anonimo.</summary>
    internal static async Task<Dictionary<Guid, string>> Names(LimbasDb db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).Select(u => new { u.Id, u.Nickname, u.Email }).ToListAsync(ct);
        return users.ToDictionary(u => u.Id, u => u.Nickname ?? (Anonymous(u.Email) ? Gone : u.Email));
    }

    private static bool Anonymous(string email) => IsAnonymous(email);

    /// <summary>L'account cancellato: l'email è sostituita da un indirizzo anonimo e la persona non ha più nome.</summary>
    internal static bool IsAnonymous(string email) => email.EndsWith("@anonimo.invalid", StringComparison.Ordinal);

    private static string? Reason(string? raw) => raw?.Trim() is { Length: > 0 and <= ReasonMax } r && !TextRules.HasHidden(r, TextRules.EmojiJoiner) ? r : null;

    internal static async Task<(User?, IResult?)> Admin(HttpContext ctx, AuthService auth)
    {
        var user = await SessionCookie.UserAsync(ctx, auth);
        if (user is null) return (null, Results.Json(new { error = "unauthorized" }, statusCode: 401));
        if (!user.IsAdmin) return (null, Results.Json(new { error = "not_admin" }, statusCode: 403));
        return (user, null);
    }
}
