// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Threading.RateLimiting;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Images;
using Limbas.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// L'immagine di profilo (facoltativa): JPG, PNG o WebP fino a 2 MB, riscritta dal server in un JPEG quadrato di 256 px.
/// Il file sta sul volume `avatars`, fuori da ogni cartella pubblica. Si dà in pubblico solo dove compare il soprannome della persona
/// (stessa regola del soprannome: lo mostra, ha dato il consenso, non è sospesa); in ogni altro caso la vede solo lei.
/// </summary>
public static class AvatarEndpoints
{
    public const string ReadPolicy = "avatar-image";

    /// <summary>La regola unica di visibilità pubblica: la stessa dei ringraziamenti e delle classifiche.</summary>
    public static bool PublicName(User u) => u.ShowName && u.Nickname != null && u.ConsentAt != null && !u.IsSuspended;

    public static void MapAvatars(this IEndpointRouteBuilder app)
    {
        app.MapPut("/v1/me/avatar", async (HttpContext ctx, AuthService auth, LimbasDb db, AvatarStore store, AvatarConverter converter,
            AvatarUploadLimit uploads, CancellationToken ct) =>
        {
            var (user, error) = await TranslateEndpoints.CompleteUser(ctx, auth);
            if (error is not null) return error;
            // Conta ogni tentativo, anche quello che poi viene rifiutato, e prima di leggere il file.
            if (!uploads.Try(user!.Id)) return Results.Json(new { error = "too_many_requests" }, statusCode: 429);
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = AvatarConverter.MaxBytes + 64 * 1024;
            if (!ctx.Request.HasFormContentType) return Results.Json(new { error = "invalid_image", reason = "missing" }, statusCode: 422);
            IFormCollection form;
            try { form = await ctx.Request.ReadFormAsync(ct); }
            catch (Exception e) when (e is InvalidDataException or BadHttpRequestException or IOException) { return Image("too_big"); }
            var file = form.Files.GetFile("image");
            if (file is null || file.Length == 0) return Image("missing");
            if (file.Length > AvatarConverter.MaxBytes) return Image("too_big");

            var key = AvatarStore.NewKey();
            ImageResult result;
            await using (var input = file.OpenReadStream()) result = await converter.ConvertAsync(input, store.PathOf(key), ct);
            if (result.Error is not null) return Image(result.Error);

            // La riga si blocca mentre si cambia la chiave: due invii insieme, o un invio e la cancellazione dell'account, non lasciano file orfani.
            string? old;
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                var row = await LockAsync(db, user.Id, ct);
                if (row is null || row.Nickname is null) { store.Delete(key); return Results.Json(new { error = "account_gone" }, statusCode: 409); }
                old = row.AvatarFile;
                await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.AvatarFile, key), ct);
                await tx.CommitAsync(ct);
            }
            store.Delete(old);
            user.AvatarFile = key;
            return Results.Ok(AuthEndpoints.Me(user, await db.Curators.Where(c => c.UserId == user.Id).Select(c => c.LanguageCode).OrderBy(c => c).ToArrayAsync(ct)));
        }).LimitBody(BodyLimits.Avatar);

        app.MapDelete("/v1/me/avatar", async (HttpContext ctx, AuthService auth, LimbasDb db, AvatarStore store, CancellationToken ct) =>
        {
            var user = await SessionCookie.UserAsync(ctx, auth);
            if (user is null) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
            string? old;
            await using (var tx = await db.Database.BeginTransactionAsync(ct))
            {
                var row = await LockAsync(db, user.Id, ct);
                old = row?.AvatarFile;
                if (row is not null) await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.AvatarFile, (string?)null), ct);
                await tx.CommitAsync(ct);
            }
            store.Delete(old);
            return Results.NoContent();
        });

        // 404 e non 403: a chi non può vederla non si dice nemmeno che esiste.
        app.MapGet("/v1/avatars/{key}", async (string key, HttpContext ctx, AuthService auth, LimbasDb db, AvatarStore store, CancellationToken ct) =>
        {
            if (!AvatarStore.IsKey(key)) return Results.NotFound(new { error = "not_found" });
            var owner = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.AvatarFile == key.ToLowerInvariant(), ct);
            if (owner is null) return Results.NotFound(new { error = "not_found" });
            var open = PublicName(owner);
            if (!open)
            {
                var me = await SessionCookie.UserAsync(ctx, auth);
                if (me is null || me.Id != owner.Id) return Results.NotFound(new { error = "not_found" });
            }
            var stream = store.Open(owner.AvatarFile);
            if (stream is null) return Results.NotFound(new { error = "not_found" });
            ctx.Response.Headers.CacheControl = open ? "public, max-age=60, must-revalidate" : "private, no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(stream, "image/jpeg");
        }).RequireRateLimiting(ReadPolicy);
    }

    /// <summary>La riga dell'utente, bloccata fino alla fine della transazione, letta fresca dal database.</summary>
    public static Task<User?> LockAsync(LimbasDb db, Guid id, CancellationToken ct) =>
        db.Users.FromSqlInterpolated($"SELECT * FROM limbas.users WHERE \"Id\" = {id} FOR UPDATE").AsNoTracking().SingleOrDefaultAsync(ct);

    private static IResult Image(string reason) => Results.Json(new { error = "invalid_image", reason }, statusCode: reason == "busy" ? 503 : 422);
}

/// <summary>Quanti invii di un'immagine può tentare una persona in un'ora (`RateLimits:AvatarPostPerHour`), riusciti o no.</summary>
public sealed class AvatarUploadLimit(IConfiguration config) : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(user =>
        RateLimitPartition.GetFixedWindowLimiter(user, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = config.GetValue("RateLimits:AvatarPostPerHour", 20),
            Window = TimeSpan.FromHours(1),
        }));

    public bool Try(Guid user)
    {
        using var lease = _limiter.AttemptAcquire(user);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
