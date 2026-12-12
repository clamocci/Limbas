// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using Limbas.Application;
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// «Diventa curatore» (/contribuisci/curatore/): come il modulo Contatti, anonimo, e una candidatura diventa una email al gestore e basta
/// (niente database, niente allegati né curriculum). Nome, email e testi non finiscono mai nei log: solo l'esito.
/// Più l'elenco pubblico delle lingue che oggi non hanno nessun curatore attivo: solo i codici, mai persone né conteggi.
/// </summary>
public static class CuratorApplicationEndpoints
{
    /// <summary>Limite per IP, come Contatti: ogni richiesta manda una email vera. Sopra c'è il tetto globale sulla posta (<see cref="MailBudget"/>).</summary>
    public const string Policy = "curator-application";
    /// <summary>Il corpo più grande possibile: 2000 + 3000 caratteri (fino a 4 byte l'uno) più gli altri campi.</summary>
    public const long MaxBodyBytes = 40 * 1024;
    public const int NameMax = 80;
    public const int EmailMax = 254;
    public const int PlaceMax = 80;
    public const int WhyMin = 20;
    public const int WhyMax = 2000;
    public const int ExperienceMin = 20;
    public const int ExperienceMax = 3000;
    private const string NeedingKey = "languages-needing-curators";

    /// <param name="Lingue">I codici delle lingue (le sette dell'archivio).</param>
    /// <param name="Paese">Facoltativo: un comune dell'elenco. Non deve combaciare con le lingue scelte.</param>
    /// <param name="Sito">Il campo trappola: nascosto agli umani, lo riempiono i programmi.</param>
    public record ApplicationRequest(string? Nome, string? Cognome, string? Email, string[]? Lingue, string? Paese, string? Perche, string? Esperienza, string? Sito = null);

    public static void MapCuratorApplications(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/curator-applications", async (ApplicationRequest req, LimbasDb db, IContactMailSender mail, MailBudget budget, IConfiguration config, ILoggerFactory logs, CancellationToken ct) =>
        {
            var log = logs.CreateLogger("CuratorApplication");
            if (!string.IsNullOrEmpty(req.Sito))
            {
                log.LogInformation("Candidatura da curatore scartata: campo trappola pieno");
                return Results.NoContent();
            }

            var nome = (req.Nome ?? "").Trim();
            var cognome = (req.Cognome ?? "").Trim();
            var email = AuthService.NormalizeEmail(req.Email);
            var paese = (req.Paese ?? "").Trim();
            var perche = Clean(req.Perche);
            var esperienza = Clean(req.Esperienza);
            var errors = new List<string>();
            // Nome e cognome finiscono nell'oggetto della email: niente a capo né caratteri di controllo (iniezione di intestazioni).
            if (!ValidName(nome)) errors.Add("nome_invalid");
            if (!ValidName(cognome)) errors.Add("cognome_invalid");
            if (email is null || email.Length > EmailMax || email.Any(char.IsWhiteSpace) || email.Any(char.IsControl)) errors.Add("email_invalid");
            var codes = (req.Lingue ?? []).Select(l => (l ?? "").Trim()).Distinct().ToList();
            var known = await db.Languages.AsNoTracking().ToDictionaryAsync(l => l.Code, l => l.Name, ct);
            if (codes.Count == 0 || codes.Any(c => !known.ContainsKey(c))) errors.Add("lingue_invalid");
            // Il paese è facoltativo, ma se c'è dev'essere un comune dell'elenco.
            Comune? comune = null;
            if (paese.Length > 0 && (paese.Length > PlaceMax || (comune = Comuni.Find(paese)) is null)) errors.Add("paese_invalid");
            if (perche.Length is < WhyMin or > WhyMax) errors.Add("perche_invalid");
            if (esperienza.Length is < ExperienceMin or > ExperienceMax) errors.Add("esperienza_invalid");
            if (errors.Count > 0) return Results.Json(new { error = "invalid_application", errors }, statusCode: 400);

            if (!MimeKit.MailboxAddress.TryParse(email!, out _)) return Results.Json(new { error = "invalid_application", errors = new[] { "email_invalid" } }, statusCode: 400);
            if (!budget.TryGlobal()) return Results.StatusCode(StatusCodes.Status429TooManyRequests);

            // Per chi legge: la persona ha già un account? ed è già curatore?
            var userId = await db.Users.AsNoTracking().Where(u => u.NormalizedEmail == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            string account;
            if (userId is null) account = "Account con questa email: no";
            else
            {
                var own = await db.Curators.AsNoTracking().Where(c => c.UserId == userId).Select(c => c.LanguageCode).ToListAsync(ct);
                account = own.Count == 0
                    ? "Account con questa email: sì, non è ancora curatore"
                    : "Account con questa email: sì, GIÀ CURATORE di " + string.Join(", ", own.Select(c => known.GetValueOrDefault(c, c)));
            }

            var to = config["Contact:Recipient"] is { Length: > 0 } configured ? configured : ContactEndpoints.DefaultRecipient;
            var body = new StringBuilder()
                .Append("Nome: ").Append(nome).Append('\n')
                .Append("Cognome: ").Append(cognome).Append('\n')
                .Append("Email: ").Append(email).Append('\n')
                .Append("Lingue: ").Append(string.Join(", ", codes.Select(c => known[c]))).Append('\n')
                .Append("Paese: ").Append(comune is null ? "(non indicato)" : $"{comune.Name} ({comune.Province})").Append('\n')
                .Append(account).Append("\n\n")
                .Append("Perché vuole diventare curatore:\n").Append(perche).Append("\n\n")
                .Append("Esperienza con la lingua:\n").Append(esperienza).Append('\n')
                .ToString();
            var sent = await mail.SendWithReplyToAsync(to, $"[Limbas] Candidatura curatore — {nome} {cognome}", body, email!, ct);
            if (!sent)
            {
                log.LogError("Candidatura da curatore non inviata");
                return Results.Json(new { error = "mail_failed" }, statusCode: 503);
            }
            log.LogInformation("Candidatura da curatore inviata");
            return Results.NoContent();
        }).RequireRateLimiting(Policy).LimitBody(MaxBodyBytes);

        // Pubblico come le altre letture anonime: solo i codici delle lingue senza nessun curatore attivo (non sospeso).
        app.MapGet("/v1/public/languages-needing-curators", async (HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            var codes = await PublicEndpoints.Cached(cache, config, NeedingKey, async () =>
            {
                var covered = await db.Curators.AsNoTracking().Where(c => !db.Users.Any(u => u.Id == c.UserId && u.IsSuspended))
                    .Select(c => c.LanguageCode).Distinct().ToListAsync(ct);
                return (IReadOnlyList<string>)await db.Languages.AsNoTracking().Where(l => !covered.Contains(l.Code)).OrderBy(l => l.Code).Select(l => l.Code).ToListAsync(ct);
            });
            PublicEndpoints.Cache(ctx);
            return Results.Ok(new { languages = codes });
        }).RequireRateLimiting(PublicEndpoints.Policy);
    }

    private static string Clean(string? s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    private static bool ValidName(string s) => s.Length is >= 1 and <= NameMax && !s.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');
}
