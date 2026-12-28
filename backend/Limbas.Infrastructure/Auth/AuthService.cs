// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net.Mail;
using System.Security.Cryptography;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Limbas.Infrastructure.Auth;

/// <summary>
/// Registrazione con email e username, conferma dell'email una volta sola, poi accesso con username (o email) e password.
/// Un link per email vale solo per il suo scopo (<see cref="TokenPurposes"/>): conferma dell'indirizzo o nuova password, mai un accesso diretto.
/// Sul database restano solo gli hash dei link e delle password.
/// </summary>
public class AuthService(LimbasDb db, IEmailSender email, IConfiguration config, TimeProvider clock, LoginThrottle throttle)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);
    /// <summary>Quanti messaggi per utente in un'ora (conferme, nuove password, avvisi): oltre, niente invio e stessa risposta.</summary>
    public const int MaxLinksPerHour = 5;
    /// <summary>
    /// Dopo questo numero di password sbagliate nella finestra, da qualunque parte arrivino, l'accesso con password di quell'account si ferma.
    /// È più alto della soglia per client (<see cref="LoginThrottle.MaxPerClient"/>): da un solo indirizzo non si ferma l'account di un altro.
    /// </summary>
    public const int MaxFailedLogins = 25;
    public static readonly TimeSpan FailedLoginWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    public static string? NormalizeEmail(string? raw)
    {
        var e = (raw ?? "").Trim().ToLowerInvariant();
        if (e.Length is < 3 or > 320 || !MailAddress.TryCreate(e, out var a) || a.Address != e || !e.Contains('@')) return null;
        return e;
    }

    public enum RegisterResult { Sent, UsernameTaken }

    /// <summary>
    /// Crea l'account NON confermato (o aggiorna quello rimasto non confermato) e manda il link di conferma. Se l'indirizzo ha già un account
    /// confermato non si tocca niente e va un avviso «hai già un account»: la risposta è la stessa, e non dice se l'indirizzo esisteva.
    /// La password si calcola sempre, anche quando poi non serve, perché il tempo non dica nulla.
    /// `next` (percorso locale, regola di <see cref="SocialLoginService.SafeNext"/>) finisce solo nel link, mai nel database.
    /// </summary>
    public async Task<RegisterResult> RegisterAsync(string normalizedEmail, string username, string password, string consentVersion, CancellationToken ct, string? next = null)
    {
        var passwordHash = PasswordHasher.Hash(password);
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);
        // Lo username preso da chiunque (anche da un account confermato di questo stesso indirizzo) è «preso» per tutti, e si controlla prima di ogni altra cosa:
        // così la risposta non cambia se l'indirizzo ha già un account. Fa eccezione solo la registrazione non confermata dello stesso indirizzo.
        var ownPending = user is { EmailConfirmedAt: null } ? user.Id : Guid.Empty;
        if (await db.Users.AnyAsync(u => u.Username == username && u.Id != ownPending, ct)) return RegisterResult.UsernameTaken;

        if (user is { EmailConfirmedAt: not null })
        {
            if (!user.IsSuspended && await UnderMailLimitAsync(user.Id, now, ct))
            {
                await RecordAsync(user.Id, TokenPurposes.Notice, now, used: true, ct);
                await email.SendAsync(user.Email, "Hai già un account su Limbas",
                    "Ciao,\n\nqualcuno (forse tu) ha provato a registrarsi su Limbas con questo indirizzo, ma un account c'è già.\n\n" +
                    $"Per entrare: {BaseUrl}/entra/\nSe non ricordi la password, nella stessa pagina c'è «Password dimenticata?».\n\n" +
                    "Se non sei stato tu, ignora questo messaggio: non è cambiato niente.\n", ct);
            }
            return RegisterResult.Sent;
        }

        // La riga dell'utente si blocca prima di scrivere: una conferma in corso (che prende lo stesso blocco) o ha già finito e la si vede, o aspetta.
        // Così una registrazione non scrive mai password e username sopra un account appena confermato.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (user is null)
        {
            user = new User { Id = Guid.NewGuid(), Email = normalizedEmail, CreatedAt = now };
            db.Users.Add(user);
        }
        else
        {
            if (user.IsSuspended) return RegisterResult.Sent;
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.users WHERE \"Id\" = {user.Id} FOR UPDATE", ct);
            await db.Entry(user).ReloadAsync(ct);
            if (user.EmailConfirmedAt is not null) return RegisterResult.Sent;     // confermato nel frattempo: non si tocca niente
            user.CreatedAt = now;          // la registrazione ricomincia: le 24 ore di attesa si contano da qui
            await db.LoginTokens.Where(t => t.UserId == user.Id && t.Purpose == TokenPurposes.ConfirmEmail && t.UsedAt == null).ExecuteDeleteAsync(ct);
        }
        user.Username = username;
        user.PasswordHash = passwordHash;
        user.PasswordChangedAt = now;
        user.ConsentVersion = consentVersion;
        user.ConsentAt = now;
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException)      // due richieste insieme: vince la prima (stesso indirizzo o stesso username)
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, ct) ? RegisterResult.Sent : RegisterResult.UsernameTaken;
        }

        if (!await UnderMailLimitAsync(user.Id, now, ct)) return RegisterResult.Sent;
        var token = await NewTokenAsync(user.Id, TokenPurposes.ConfirmEmail, now, ct);
        await email.SendAsync(user.Email, "Conferma il tuo indirizzo su Limbas",
            "Ciao,\n\nper finire la registrazione su Limbas apri questo link (vale 30 minuti e si può usare una volta sola):\n\n" +
            $"{BaseUrl}/entra/conferma/?token={token}{NextParam(next)}\n\n" +
            "Se non ti sei registrato tu, ignora questo messaggio: senza il link l'account non si apre.\n", ct);
        return RegisterResult.Sent;
    }

    private string BaseUrl => (config["Web:BaseUrl"] ?? "http://limbas.localhost").TrimEnd('/');

    private async Task<bool> UnderMailLimitAsync(Guid userId, DateTimeOffset now, CancellationToken ct) =>
        await db.LoginTokens.CountAsync(t => t.UserId == userId && t.ExpiresAt > now.Add(LinkLifetime - TimeSpan.FromHours(1)), ct) < MaxLinksPerHour;

    private async Task<string> NewTokenAsync(Guid userId, string purpose, DateTimeOffset now, CancellationToken ct)
    {
        var token = ProjectTokens.Generate().Replace("lmb_", "lnk_");
        db.LoginTokens.Add(new LoginToken
        {
            Id = Guid.NewGuid(), UserId = userId, TokenHash = ProjectTokens.Hash(token), ExpiresAt = now.Add(LinkLifetime), Purpose = purpose,
        });
        await db.SaveChangesAsync(ct);
        return token;
    }

    private async Task RecordAsync(Guid userId, string purpose, DateTimeOffset now, bool used, CancellationToken ct)
    {
        db.LoginTokens.Add(new LoginToken
        {
            Id = Guid.NewGuid(), UserId = userId, TokenHash = ProjectTokens.Hash("nota-" + Guid.NewGuid().ToString("N")), ExpiresAt = now.Add(LinkLifetime),
            Purpose = purpose, UsedAt = used ? now : null,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>`&next=…` se `next` è un percorso locale valido; altrimenti niente (si ignora).</summary>
    private static string NextParam(string? next)
    {
        if (string.IsNullOrEmpty(next) || SocialLoginService.SafeNext(next) != next || next == SocialLoginService.DefaultNext) return "";
        return "&next=" + Uri.EscapeDataString(next);
    }

    public enum ConfirmResult { Confirmed, Invalid, WrongPassword }

    /// <summary>
    /// Consuma il link di conferma (una volta sola) e conferma l'indirizzo. Serve la password scelta alla registrazione: chi ha registrato un
    /// indirizzo non suo (pre-hijacking) non può farlo confermare a chi possiede la casella, perché questi non la conosce. Il link non apre
    /// mai una sessione (nessun login CSRF): si entra poi da «Entra». Con la password sbagliata il link non si consuma.
    /// Un link di altro scopo non vale.
    /// </summary>
    public async Task<ConfirmResult> ConfirmEmailAsync(string token, string? password, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = ProjectTokens.Hash(token ?? "");
        var peek = await (from t in db.LoginTokens join u in db.Users on t.UserId equals u.Id
                          where t.TokenHash == hash && t.Purpose == TokenPurposes.ConfirmEmail && t.UsedAt == null && t.ExpiresAt > now
                          select new { u.Id, u.PasswordHash, u.IsSuspended }).SingleOrDefaultAsync(ct);
        var pw = password ?? "";
        // La password si verifica sempre (anche contro il segnaposto), perché il tempo non dica niente.
        var ok = PasswordHasher.Verify(pw.Length <= CredentialRules.PasswordMax ? pw : "", peek?.PasswordHash ?? PasswordHasher.Decoy) && peek?.PasswordHash is not null;
        if (peek is null || peek.IsSuspended) return ConfirmResult.Invalid;
        if (!ok) return ConfirmResult.WrongPassword;
        // Blocco della riga, poi si controlla che la password verificata sia ancora quella (una registrazione ricominciata nel frattempo la cambia)
        // e si consuma il link e si conferma nella stessa transazione.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM limbas.users WHERE \"Id\" = {peek.Id} FOR UPDATE", ct);
        var current = await db.Users.AsNoTracking().Where(u => u.Id == peek.Id).Select(u => u.PasswordHash).SingleAsync(ct);
        if (current != peek.PasswordHash) return ConfirmResult.WrongPassword;
        var userId = await ConsumeAsync(token!, TokenPurposes.ConfirmEmail, ct);
        if (userId is null) return ConfirmResult.Invalid;
        await db.Users.Where(u => u.Id == userId && u.EmailConfirmedAt == null).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmedAt, now), ct);
        await tx.CommitAsync(ct);
        return ConfirmResult.Confirmed;
    }

    /// <summary>Segna il link usato, condizionato (anche con due richieste insieme ne passa una): l'utente, o null se non vale (altro scopo, scaduto, già usato).</summary>
    private async Task<Guid?> ConsumeAsync(string token, string purpose, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = ProjectTokens.Hash(token ?? "");
        var used = await db.LoginTokens.Where(t => t.TokenHash == hash && t.Purpose == purpose && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now), ct);
        if (used != 1) return null;
        return await db.LoginTokens.Where(t => t.TokenHash == hash).Select(t => t.UserId).SingleAsync(ct);
    }

    /// <summary>
    /// Accesso con username o email e password. Qualunque motivo di rifiuto (utente sconosciuto, nessuna password, password sbagliata,
    /// account non confermato, sospeso o fermo per i troppi tentativi) dà <c>null</c>, e il lavoro è lo stesso: la password si verifica sempre.
    /// </summary>
    public async Task<(string Session, User User)?> LoginAsync(string? identifier, string? password, string client, CancellationToken ct)
    {
        var id = (identifier ?? "").Trim().ToLowerInvariant();
        var pw = password ?? "";
        User? user = null;
        if (id.Length is > 0 and <= 320 && pw.Length <= CredentialRules.PasswordMax)
        {
            var byEmail = id.Contains('@');
            user = byEmail ? await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == id, ct)
                           : await db.Users.SingleOrDefaultAsync(u => u.Username == id, ct);
        }
        var ok = PasswordHasher.Verify(pw.Length <= CredentialRules.PasswordMax ? pw : "", user?.PasswordHash ?? PasswordHasher.Decoy) && user?.PasswordHash is not null;
        if (user is null) return null;
        var now = clock.GetUtcNow();
        if (user.PasswordHash is null) return null;
        // Chi è già fermo non conta più: i suoi tentativi non allungano il blocco.
        if (throttle.IsBlocked(user.Id, client)) return null;
        var locked = user.LockedUntil > now;
        var known = throttle.IsKnown(user.Id, client);
        if (!ok)
        {
            if (!locked) await RegisterFailureAsync(user.Id, client, now, ct);
            else if (known) throttle.Failed(user.Id, client);      // il client riconosciuto passa il blocco dell'account: la sua soglia deve contare
            return null;
        }
        if ((locked && !known) || user.IsSuspended || user.EmailConfirmedAt is null) return null;

        throttle.Succeeded(user.Id, client);
        // Durante un blocco il conto dell'account resta: l'accesso del proprietario non ridà tentativi agli altri.
        if (!locked && (user.FailedLoginCount != 0 || user.LockedUntil is not null || user.FailedLoginWindowStart is not null))
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.FailedLoginCount, 0).SetProperty(u => u.FailedLoginWindowStart, (DateTimeOffset?)null).SetProperty(u => u.LockedUntil, (DateTimeOffset?)null), ct);
        if (PasswordHasher.NeedsRehash(user.PasswordHash))
        {
            var fresh = PasswordHasher.Hash(pw);
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, fresh), ct);
        }
        return (await OpenSessionAsync(user.Id, now, ct), user);
    }

    /// <summary>Un tentativo sbagliato, contato per il client e in un colpo solo sul database (due richieste insieme non si perdono).</summary>
    private async Task RegisterFailureAsync(Guid userId, string client, DateTimeOffset now, CancellationToken ct)
    {
        throttle.Failed(userId, client);
        var cut = now - FailedLoginWindow;
        var until = now + LockDuration;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE limbas.users SET
              "FailedLoginCount" = CASE WHEN "FailedLoginWindowStart" IS NULL OR "FailedLoginWindowStart" < {cut} THEN 1 ELSE "FailedLoginCount" + 1 END,
              "LockedUntil" = CASE WHEN (CASE WHEN "FailedLoginWindowStart" IS NULL OR "FailedLoginWindowStart" < {cut} THEN 1 ELSE "FailedLoginCount" + 1 END) >= {MaxFailedLogins}
                                   THEN {until} ELSE "LockedUntil" END,
              "FailedLoginWindowStart" = CASE WHEN "FailedLoginWindowStart" IS NULL OR "FailedLoginWindowStart" < {cut} THEN {now} ELSE "FailedLoginWindowStart" END
            WHERE "Id" = {userId}
            """, ct);
    }

    /// <summary>«Password dimenticata» e «Imposta la password»: se l'indirizzo ha un account confermato, manda il link. Non dice mai se c'era.</summary>
    public async Task ForgotPasswordAsync(string normalizedEmail, Func<bool> mayMail, Action mailNotSent, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);
        if (user is null || user.EmailConfirmedAt is null || user.IsSuspended || !await UnderMailLimitAsync(user.Id, now, ct) || !mayMail()) return;
        var token = await NewTokenAsync(user.Id, TokenPurposes.ResetPassword, now, ct);
        var sent = await TrySendLinkAsync(user.Email, "Scegli una nuova password per Limbas",
            "Ciao,\n\nper scegliere una nuova password (o impostarne una, se finora entravi senza) apri questo link: vale 30 minuti e si può usare una volta sola.\n\n" +
            $"{BaseUrl}/entra/nuova-password/?token={token}\n\n" +
            "Quando la cambi, le altre sessioni aperte si chiudono. Se non l'hai chiesto tu, ignora questo messaggio: la password di prima resta com'è.\n", token, ct);
        if (!sent) mailNotSent();
    }

    /// <summary>Manda un link; se l'invio fallisce il link si cancella: non resta valido, non conta nel tetto per destinatario e non blocca il tentativo successivo.</summary>
    private async Task<bool> TrySendLinkAsync(string to, string subject, string body, string token, CancellationToken ct)
    {
        var sent = false;
        try { sent = await email.SendAsync(to, subject, body, ct); }
        catch (Exception) { }
        if (!sent) await db.LoginTokens.Where(t => t.TokenHash == ProjectTokens.Hash(token)).ExecuteDeleteAsync(CancellationToken.None);
        return sent;
    }

    /// <summary>
    /// Per l'amministratore creato all'avvio senza password: se l'account è confermato, non ha password e non c'è già un link di «nuova password»
    /// ancora valido, manda il link (30 minuti, una volta sola). <c>true</c> se l'ha mandato. Un riavvio con il link ancora valido non ne manda un altro.
    /// </summary>
    public async Task<bool> SendInitialPasswordLinkAsync(string normalizedEmail, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);
        if (user is null || user.PasswordHash is not null || user.EmailConfirmedAt is null || user.IsSuspended) return false;
        if (await db.LoginTokens.AnyAsync(t => t.UserId == user.Id && t.Purpose == TokenPurposes.ResetPassword && t.UsedAt == null && t.ExpiresAt > now, ct)) return false;
        if (!await UnderMailLimitAsync(user.Id, now, ct)) return false;
        var token = await NewTokenAsync(user.Id, TokenPurposes.ResetPassword, now, ct);
        return await TrySendLinkAsync(user.Email, "Scegli la password di Limbas",
            "Ciao,\n\nper scegliere la password dell'amministratore di Limbas apri questo link: vale 30 minuti e si può usare una volta sola.\n\n" +
            $"{BaseUrl}/entra/nuova-password/?token={token}\n\nSe non te l'aspettavi, ignora questo messaggio.\n", token, ct);
    }

    /// <summary>Il risultato di una nuova password: <c>null</c> se è andata, altrimenti un codice (`invalid_or_expired` o un errore di <see cref="CredentialRules"/>).</summary>
    public async Task<string?> ResetPasswordAsync(string token, string newPassword, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var hash = ProjectTokens.Hash(token ?? "");
        // Si guarda prima, senza consumare: una password troppo corta non deve bruciare il link.
        var peek = await (from t in db.LoginTokens join u in db.Users on t.UserId equals u.Id
                          where t.TokenHash == hash && t.Purpose == TokenPurposes.ResetPassword && t.UsedAt == null && t.ExpiresAt > now
                          select new { u.Id, u.Username, u.Email, u.IsSuspended }).SingleOrDefaultAsync(ct);
        if (peek is null || peek.IsSuspended) return "invalid_or_expired";
        var problem = CredentialRules.CheckPassword(newPassword, peek.Username, peek.Email);
        if (problem is not null) return problem;
        var newHash = PasswordHasher.Hash(newPassword);

        var userId = await ConsumeAsync(token!, TokenPurposes.ResetPassword, ct);
        if (userId is null) return "invalid_or_expired";
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.PasswordHash, newHash).SetProperty(u => u.PasswordChangedAt, now)
            .SetProperty(u => u.FailedLoginCount, 0).SetProperty(u => u.FailedLoginWindowStart, (DateTimeOffset?)null).SetProperty(u => u.LockedUntil, (DateTimeOffset?)null), ct);
        throttle.Forget(userId.Value);
        await db.Sessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);        // chi aveva la vecchia password perde ogni sessione
        await db.LoginTokens.Where(t => t.UserId == userId && t.Purpose == TokenPurposes.ResetPassword && t.UsedAt == null).ExecuteDeleteAsync(ct);
        return null;
    }

    /// <summary>Cambio dal profilo: serve la password attuale. Le altre sessioni si chiudono, quella in uso resta. <c>null</c> se è andato.</summary>
    public async Task<string?> ChangePasswordAsync(User user, string? current, string? newPassword, string? sessionToken, string client, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (user.PasswordHash is null) return "no_password";
        var fresh = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id, ct);
        var ok = PasswordHasher.Verify((current ?? "").Length <= CredentialRules.PasswordMax ? current ?? "" : "", fresh.PasswordHash);
        var locked = fresh.LockedUntil > now;
        if ((locked && !throttle.IsKnown(user.Id, client)) || throttle.IsBlocked(user.Id, client)) return "wrong_password";
        if (!ok)
        {
            if (locked) throttle.Failed(user.Id, client);
            else await RegisterFailureAsync(user.Id, client, now, ct);
            return "wrong_password";
        }
        var problem = CredentialRules.CheckPassword(newPassword, fresh.Username, fresh.Email);
        if (problem is not null) return problem;
        var newHash = PasswordHasher.Hash(newPassword!);
        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.PasswordHash, newHash).SetProperty(u => u.PasswordChangedAt, now)
            .SetProperty(u => u.FailedLoginCount, 0).SetProperty(u => u.FailedLoginWindowStart, (DateTimeOffset?)null).SetProperty(u => u.LockedUntil, (DateTimeOffset?)null), ct);
        throttle.Forget(user.Id);
        throttle.Succeeded(user.Id, client);      // chi ha appena cambiato la password resta riconosciuto
        var keep = string.IsNullOrEmpty(sessionToken) ? "" : ProjectTokens.Hash(sessionToken);
        await db.Sessions.Where(s => s.UserId == user.Id && s.TokenHash != keep).ExecuteDeleteAsync(ct);
        return null;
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
