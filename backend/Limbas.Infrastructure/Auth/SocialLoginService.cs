// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Limbas.Infrastructure.Auth;

/// <summary>Esito di un accesso esterno. Gli errori sono un insieme chiuso di codici: niente dettagli, token o email.</summary>
public record SocialOutcome(string? Session, string? Error, string? Next, bool ProfileComplete);

public record SocialStart(string Url, string Binding);

/// <summary>Accesso con Google o Apple: authorization code lato server, con state, nonce e PKCE.</summary>
public class SocialLoginService(LimbasDb db, AuthService auth, OidcClient oidc, IConfiguration config, TimeProvider clock, ILogger<SocialLoginService> log)
{
    public static readonly TimeSpan FlowLifetime = TimeSpan.FromMinutes(10);
    public const string DefaultNext = "/";

    /// <summary>
    /// Solo un percorso locale, e sempre uno che comincia con UNA sola barra: i segmenti `.` e `..` si risolvono qui (un `/.//host` non
    /// diventa `//host`), mai `\`, mai caratteri di controllo, mai `.`, `/` o `\` scritti con la percentuale (nemmeno codificati due
    /// volte). La stessa regola sta nel gate e nel sito; i tre si provano con gli stessi casi (test-vettori/prossimo.json).
    /// </summary>
    public static string SafeNext(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length > 512 || raw[0] != '/') return DefaultNext;
        foreach (var c in raw) if (c < 0x20 || c == 0x7f || c == '\\') return DefaultNext;
        var fine = raw.AsSpan().IndexOfAny('?', '#');
        var percorso = fine < 0 ? raw : raw[..fine];
        var coda = fine < 0 ? "" : raw[fine..];
        if (PercentEncodedRx.IsMatch(percorso)) return DefaultNext;

        var parti = percorso[1..].Split('/');
        var fuori = new List<string>();
        var barraFinale = false;
        for (var i = 0; i < parti.Length; i++)
        {
            var ultima = i == parti.Length - 1;
            if (parti[i] == ".") { barraFinale |= ultima; continue; }
            if (parti[i] == "..") { if (fuori.Count > 0) fuori.RemoveAt(fuori.Count - 1); barraFinale |= ultima; continue; }
            if (parti[i].Length == 0 && ultima) { barraFinale = true; continue; }
            fuori.Add(parti[i]);
        }
        var risolto = "/" + string.Join('/', fuori) + (barraFinale && fuori.Count > 0 ? "/" : "");
        return risolto.StartsWith("//", StringComparison.Ordinal) ? DefaultNext : risolto + coda;
    }

    private static readonly System.Text.RegularExpressions.Regex PercentEncodedRx = new(
        "%(25)?(2e|2f|5c|[01][0-9a-f]|7f)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(50));

    public static string RedirectUri(IConfiguration config, string provider) =>
        $"{(config["Web:BaseUrl"] ?? "http://limbas.localhost").TrimEnd('/')}/api/v1/auth/{provider}/callback";

    private static string Random() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    /// <summary>Prepara il flusso e dà l'indirizzo del provider; il cookie `Binding` lega il flusso a questo browser.</summary>
    public async Task<SocialStart> StartAsync(SocialProvider p, string? next, CancellationToken ct)
    {
        string state = Random(), nonce = Random(), binding = Random();
        var verifier = p.UsesPkce ? Random() : null;
        db.ExternalLoginStates.Add(new ExternalLoginState
        {
            Id = Guid.NewGuid(), StateHash = ProjectTokens.Hash(state), BindingHash = ProjectTokens.Hash(binding), Provider = p.Name,
            Nonce = nonce, Verifier = verifier, Next = SafeNext(next), ExpiresAt = clock.GetUtcNow().Add(FlowLifetime),
        });
        await db.SaveChangesAsync(ct);

        var q = new List<string>
        {
            "response_type=code", $"client_id={Uri.EscapeDataString(p.ClientId)}",
            $"redirect_uri={Uri.EscapeDataString(RedirectUri(config, p.Name))}",
            "scope=openid%20email", $"state={state}", $"nonce={nonce}",
        };
        if (verifier is not null)
            q.Add("code_challenge=" + Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).Replace('+', '-').Replace('/', '_').TrimEnd('=') + "&code_challenge_method=S256");
        if (p.FormPost) q.Add("response_mode=form_post");

        var endpoint = await oidc.AuthorizationEndpointAsync(p, ct);
        return new(endpoint + (endpoint.Contains('?') ? '&' : '?') + string.Join('&', q), binding);
    }

    /// <summary>Conclude il flusso: verifica lo state, scambia il code, valida l'id_token e apre la sessione.</summary>
    public async Task<SocialOutcome> CompleteAsync(SocialProvider p, string? state, string? binding, string? code, string? providerError, CancellationToken ct)
    {
        // Lo state si consuma subito, qualunque cosa segua: un uso solo.
        var hash = string.IsNullOrEmpty(state) ? null : ProjectTokens.Hash(state);
        var row = hash is null ? null : await db.ExternalLoginStates.SingleOrDefaultAsync(s => s.StateHash == hash, ct);
        if (row is null || await db.ExternalLoginStates.Where(s => s.Id == row.Id).ExecuteDeleteAsync(ct) != 1)
            return Fail("non_riuscito", null);
        if (row.Provider != p.Name || row.ExpiresAt <= clock.GetUtcNow() || string.IsNullOrEmpty(binding)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(row.BindingHash), Encoding.ASCII.GetBytes(ProjectTokens.Hash(binding))))
            return Fail("non_riuscito", null);

        if (!string.IsNullOrEmpty(providerError))
            return Fail(providerError is "access_denied" or "user_cancelled_authorize" ? "annullato" : "non_riuscito", row.Next);
        if (string.IsNullOrEmpty(code)) return Fail("non_riuscito", row.Next);

        string subject, email = "";
        bool verified, hosted;
        try
        {
            var idToken = await oidc.ExchangeCodeAsync(p, code, RedirectUri(config, p.Name), row.Verifier, ct);
            var jwt = idToken is null ? null : await oidc.ValidateIdTokenAsync(p, idToken, ct);
            if (jwt is null) return Fail("non_riuscito", row.Next);
            var nonce = jwt.TryGetClaim("nonce", out var n) ? n.Value : "";
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(nonce), Encoding.UTF8.GetBytes(row.Nonce)))
                return Fail("non_riuscito", row.Next);
            subject = jwt.Subject ?? "";
            if (subject.Length is 0 or > 255) return Fail("non_riuscito", row.Next);
            if (jwt.TryGetClaim("email", out var e)) email = e.Value;
            // Apple manda `email_verified` anche come stringa "true".
            // Claim `hd` di Google: l'indirizzo è di un dominio gestito (Workspace), quindi il dominio garantisce chi lo possiede.
            hosted = jwt.TryGetClaim("hd", out var hd) && !string.IsNullOrWhiteSpace(hd.Value);
            verified = jwt.TryGetClaim("email_verified", out var v) && string.Equals(v.Value, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)      // anche il timeout di HttpClient (TaskCanceledException) è «non riuscito»
        {
            log.LogWarning("Accesso {Provider} non riuscito: {Tipo}", p.Name, e.GetType().Name);
            return Fail("non_riuscito", row.Next);
        }

        var verifiedEmail = verified ? AuthService.NormalizeEmail(email) : null;
        var (user, error) = await ResolveUserAsync(p.Name, subject, verifiedEmail, CanLinkExisting(p.Name, verifiedEmail, hosted), ct);
        if (user is null) return Fail(error!, row.Next);
        var session = await auth.OpenSessionAsync(user.Id, clock.GetUtcNow(), ct);
        return new(session, null, row.Next, user.ConsentAt != null && !string.IsNullOrEmpty(user.Nickname));
    }

    /// <summary>
    /// Collegare un accesso a un utente Limbas già esistente per email vale solo se il provider garantisce chi possiede l'indirizzo.
    /// Apple sì (email verificata, anche il relay). Google solo per @gmail.com / @googlemail.com (esattamente, senza equivalenze) o un dominio gestito (`hd`).
    /// Macondo no: la sua email verificata non prova che sia anche l'account Limbas. Il divieto vale per gli utenti già confermati: chi non ha mai confermato l'indirizzo non ha un proprietario da difendere.
    /// </summary>
    public static bool CanLinkExisting(string provider, string? verifiedEmail, bool hosted) =>
        provider == "apple" || (provider == "google" && hosted)
        || (provider == "google" && verifiedEmail is not null && verifiedEmail[(verifiedEmail.LastIndexOf('@') + 1)..] is "gmail.com" or "googlemail.com");

    private static SocialOutcome Fail(string code, string? next) => new(null, code, next, false);

    /// <summary>(Provider, Subject) noto → quell'utente; altrimenti per email verificata si collega o si crea.</summary>
    private async Task<(User? User, string? Error)> ResolveUserAsync(string provider, string subject, string? verifiedEmail, bool canLinkExisting, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var known = await (from l in db.ExternalLogins join u in db.Users on l.UserId equals u.Id
                               where l.Provider == provider && l.Subject == subject select u).SingleOrDefaultAsync(ct);
            if (known is not null) return known.IsSuspended ? (null, "sospeso") : (known, null);
            if (verifiedEmail is null) return (null, "email_mancante");

            var now = clock.GetUtcNow();
            var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == verifiedEmail, ct);
            if (user is { IsSuspended: true }) return (null, "sospeso");
            if (user is null)
            {
                user = new User { Id = Guid.NewGuid(), Email = verifiedEmail, CreatedAt = now, EmailConfirmedAt = now };
                db.Users.Add(user);
            }
            else if (!canLinkExisting && user.EmailConfirmedAt is not null)
            {
                // Un callback parallelo dello stesso accesso può aver creato utente e collegamento dopo la prima lettura.
                if (await db.ExternalLogins.AnyAsync(l => l.Provider == provider && l.Subject == subject, ct))
                {
                    db.ChangeTracker.Clear();
                    continue;
                }
                return (null, "usa_email");     // un account già confermato non si aggancia: chi lo possiede entra con username e password (o reimposta la password)
            }
            else if (user.EmailConfirmedAt is null)
            {
                // Pre-hijacking: chi aveva chiesto un link per questo indirizzo non deve restare in gioco.
                await db.Sessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(ct);
                await db.LoginTokens.Where(t => t.UserId == user.Id).ExecuteDeleteAsync(ct);
                // Anche la registrazione con password: chi l'aveva fatta per questo indirizzo senza confermarlo non deve poter entrare dopo.
                user.PasswordHash = null; user.PasswordChangedAt = null; user.Username = null;
                user.FailedLoginCount = 0; user.FailedLoginWindowStart = null; user.LockedUntil = null;
                user.EmailConfirmedAt = now;
            }
            db.ExternalLogins.Add(new ExternalLogin { Id = Guid.NewGuid(), UserId = user.Id, Provider = provider, Subject = subject, CreatedAt = now });
            try
            {
                await db.SaveChangesAsync(ct);
                return (user, null);
            }
            catch (DbUpdateException)      // corsa con un'altra richiesta (stesso subject o stessa email): si rilegge e si riprova
            {
                db.ChangeTracker.Clear();
            }
        }
        return (null, "non_riuscito");
    }
}
