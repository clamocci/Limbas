// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net.Mail;
using System.Security.Cryptography;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Limbas.Infrastructure.Auth;

/// <summary>Accesso con link via email, senza password (D6). Sul database restano solo gli hash.</summary>
public class AuthService(LimbasDb db, IEmailSender email, IConfiguration config, TimeProvider clock)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);
    public const int MaxLinksPerHour = 5;

    public static string? NormalizeEmail(string? raw)
    {
        var e = (raw ?? "").Trim().ToLowerInvariant();
        if (e.Length is < 3 or > 320 || !MailAddress.TryCreate(e, out var a) || a.Address != e || !e.Contains('@')) return null;
        return e;
    }

    /// <summary>Crea (se serve) l'utente e manda il link. Non dice mai se l'indirizzo esisteva già.
    /// `next` (percorso locale, regola di <see cref="SocialLoginService.SafeNext"/>) finisce solo nel link, mai nel database.</summary>
    public async Task RequestLinkAsync(string normalizedEmail, CancellationToken ct, string? next = null)
    {
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);
        if (user is null)
        {
            user = new User { Id = Guid.NewGuid(), Email = normalizedEmail, CreatedAt = now };
            db.Users.Add(user);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)      // due richieste insieme per lo stesso indirizzo nuovo: vince la prima
            {
                db.Entry(user).State = EntityState.Detached;
                user = await db.Users.SingleAsync(u => u.NormalizedEmail == normalizedEmail, ct);
            }
        }
        if (user.IsSuspended) return;

        var recenti = await db.LoginTokens.CountAsync(t => t.UserId == user.Id && t.ExpiresAt > now.Add(LinkLifetime - TimeSpan.FromHours(1)), ct);
        if (recenti >= MaxLinksPerHour) return;          // niente invio, stessa risposta

        var token = ProjectTokens.Generate().Replace("lmb_", "lnk_");
        db.LoginTokens.Add(new LoginToken
        {
            Id = Guid.NewGuid(), UserId = user.Id, TokenHash = ProjectTokens.Hash(token), ExpiresAt = now.Add(LinkLifetime),
        });
        await db.SaveChangesAsync(ct);

        var baseUrl = (config["Web:BaseUrl"] ?? "http://limbas.localhost").TrimEnd('/');
        await email.SendAsync(user.Email, "Il tuo link per entrare in Limbas",
            $"Ciao,\n\nper entrare in Limbas apri questo link (vale 30 minuti e si può usare una volta sola):\n\n" +
            $"{baseUrl}/entra/?token={token}{NextParam(next)}\n\n" +
            "Se non l'hai chiesto tu, ignora questo messaggio.\n", ct);
    }

    /// <summary>`&next=…` se `next` è un percorso locale valido; altrimenti niente (si ignora).</summary>
    private static string NextParam(string? next)
    {
        if (string.IsNullOrEmpty(next) || SocialLoginService.SafeNext(next) != next || next == SocialLoginService.DefaultNext) return "";
        return "&next=" + Uri.EscapeDataString(next);
    }

    /// <summary>Consuma il link e apre una sessione. Restituisce il token di sessione, o null.</summary>
    public async Task<(string Session, User User)?> ConfirmAsync(string token, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = ProjectTokens.Hash(token ?? "");
        // Un solo uso, anche con due richieste insieme: l'aggiornamento è condizionato.
        var used = await db.LoginTokens.Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        if (used != 1) return null;

        var userId = await db.LoginTokens.Where(t => t.TokenHash == hash).Select(t => t.UserId).SingleAsync(ct);
        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        if (user.IsSuspended) return null;
        if (user.EmailConfirmedAt is null)
        {
            user.EmailConfirmedAt = now;
            await db.SaveChangesAsync(ct);
        }

        var session = await OpenSessionAsync(user.Id, now, ct);
        return (session, user);
    }

    /// <summary>Apre una sessione per l'utente e restituisce il token (sul database resta l'hash).</summary>
    public async Task<string> OpenSessionAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var session = "ses_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        db.Sessions.Add(new Session
        {
            Id = Guid.NewGuid(), UserId = userId, TokenHash = ProjectTokens.Hash(session), CreatedAt = now, ExpiresAt = now.Add(SessionLifetime),
        });
        await db.SaveChangesAsync(ct);
        return session;
    }

    public async Task<User?> UserForSessionAsync(string? sessionToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sessionToken)) return null;
        var now = clock.GetUtcNow();
        var hash = ProjectTokens.Hash(sessionToken);
        return await (from s in db.Sessions join u in db.Users on s.UserId equals u.Id
                      where s.TokenHash == hash && s.ExpiresAt > now && !u.IsSuspended
                      select u).SingleOrDefaultAsync(ct);
    }

    public Task LogoutAsync(string? sessionToken, CancellationToken ct) =>
        string.IsNullOrEmpty(sessionToken) ? Task.CompletedTask
            : db.Sessions.Where(s => s.TokenHash == ProjectTokens.Hash(sessionToken)).ExecuteDeleteAsync(ct);
}
