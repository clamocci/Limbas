// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text;
using Limbas.Application;
using Limbas.Infrastructure.Auth;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Il modulo «Scrivici» della pagina Contatti (/contatti/): anonimo, un messaggio diventa una email al gestore e basta (niente database).
/// Nome, email e testo non finiscono mai nei log: solo l'esito e il motivo.
/// </summary>
public static class ContactEndpoints
{
    /// <summary>
    /// Limite per IP, stretto: ogni richiesta manda una email vera. Conta ogni richiesta che arriva, anche quelle
    /// poi rifiutate (400) o fallite (503): con il default a 15 l'ora un errore di battitura non blocca nessuno.
    /// Sopra c'è il tetto sulla posta dei moduli (<see cref="MailBudget.TryForms"/>), separato da quello dell'accesso.
    /// </summary>
    public const string Policy = "contact";
    public const string DefaultRecipient = "contatti@limbas.app";
    /// <summary>Il corpo più grande possibile: 3000 caratteri di messaggio (fino a 4 byte l'uno) più gli altri campi.</summary>
    public const long MaxBodyBytes = 32 * 1024;
    public const int NameMax = 80;
    public const int EmailMax = 254;
    public const int MessageMin = 10;
    public const int MessageMax = 3000;

    /// <summary>L'elenco chiuso dei motivi: il valore stabile dei client e l'etichetta che compare nella email.</summary>
    public static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>
    {
        ["informazioni"] = "Informazioni su Limbas",
        ["collaborare"] = "Voglio collaborare (scuole, associazioni, enti)",
        ["errore"] = "Segnalare un errore",
        ["dati-licenze"] = "Dati e licenze",
        ["stampa"] = "Stampa e comunicazione",
        ["altro"] = "Altro",
    };

    /// <param name="Sito">Il campo trappola: nascosto agli umani, lo riempiono i programmi.</param>
    public record ContactRequest(string? Nome, string? Cognome, string? Email, string? Motivo, string? Messaggio, string? Sito = null);

    public static void MapContact(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/contact", async (ContactRequest req, HttpContext ctx, IContactMailSender mail, MailBudget budget, IConfiguration config, ILoggerFactory logs, CancellationToken ct) =>
        {
            var log = logs.CreateLogger("Contact");
            if (!string.IsNullOrEmpty(req.Sito))
            {
                log.LogInformation("Messaggio di contatto scartato: campo trappola pieno");
                return Results.NoContent();
            }

            var nome = (req.Nome ?? "").Trim();
            var cognome = (req.Cognome ?? "").Trim();
            var email = AuthService.NormalizeEmail(req.Email);
            var messaggio = (req.Messaggio ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            var errors = new List<string>();
            // Nome e cognome finiscono nell'oggetto della email: niente a capo né caratteri di controllo (iniezione di intestazioni).
            if (!MailText.ValidName(nome, NameMax)) errors.Add("nome_invalid");
            if (!MailText.ValidName(cognome, NameMax)) errors.Add("cognome_invalid");
            if (email is null || email.Length > EmailMax || email.Any(char.IsWhiteSpace) || email.Any(char.IsControl)) errors.Add("email_invalid");
            if (req.Motivo is null || !Reasons.ContainsKey(req.Motivo)) errors.Add("motivo_invalid");
            if (messaggio.Length is < MessageMin or > MessageMax) errors.Add("messaggio_invalid");
            if (errors.Count > 0) return Results.Json(new { error = "invalid_contact", errors }, statusCode: 400);

            if (!MimeKit.MailboxAddress.TryParse(email!, out _)) return Results.Json(new { error = "invalid_contact", errors = new[] { "email_invalid" } }, statusCode: 400);
            if (!budget.TryForms(ClientKey.Of(ctx))) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            // Nei log va la chiave dell'elenco, non il testo arrivato con la richiesta.
            var motivo = Reasons.Keys.First(k => k == req.Motivo);
            var reason = Reasons[motivo];
            var to = config["Contact:Recipient"] is { Length: > 0 } configured ? configured : DefaultRecipient;
            var body = new StringBuilder()
                .Append("Nome: ").Append(nome).Append('\n')
                .Append("Cognome: ").Append(cognome).Append('\n')
                .Append("Email: ").Append(email).Append('\n')
                .Append("Motivo: ").Append(reason).Append("\n\n")
                .Append(messaggio).Append('\n')
                .ToString();
            var sent = await mail.SendWithReplyToAsync(to, $"[Limbas] {reason} — {MailText.Subject(nome)} {MailText.Subject(cognome)}", body, email!, ct);
            if (!sent)
            {
                log.LogError("Messaggio di contatto non inviato: motivo {Motivo}", motivo);
                return Results.Json(new { error = "mail_failed" }, statusCode: 503);
            }
            log.LogInformation("Messaggio di contatto inviato: motivo {Motivo}", motivo);
            return Results.NoContent();
        }).RequireRateLimiting(Policy).LimitBody(MaxBodyBytes);
    }
}
