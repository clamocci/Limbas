// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace Limbas.Infrastructure.Auth;

/// <summary>Invio via SMTP. L'indirizzo del destinatario non finisce mai nei log.</summary>
public class SmtpEmailSender(IConfiguration config, ILogger<SmtpEmailSender> log) : IEmailSender, IContactMailSender
{
    public async Task SendAsync(string to, string subject, string textBody, CancellationToken ct) =>
        await TrySendAsync(to, subject, textBody, null, ct);

    /// <summary>Come <see cref="SendAsync"/>, ma dice se l'invio è riuscito (il modulo di contatto non può rispondere «ok» a un messaggio perso).</summary>
    public Task<bool> SendWithReplyToAsync(string to, string subject, string textBody, string replyTo, CancellationToken ct) =>
        TrySendAsync(to, subject, textBody, replyTo, ct);

    private async Task<bool> TrySendAsync(string to, string subject, string textBody, string? replyTo, CancellationToken ct)
    {
        try
        {
            var msg = new MimeMessage();
            msg.From.Add(MailboxAddress.Parse(config["Smtp:From"] ?? "Limbas <limbas@limbas.localhost>"));
            msg.To.Add(MailboxAddress.Parse(to));
            if (replyTo is not null) msg.ReplyTo.Add(MailboxAddress.Parse(replyTo));
            msg.Subject = subject;
            msg.Body = new TextPart("plain") { Text = textBody };

            using var smtp = new SmtpClient();
            _ = bool.TryParse(config["Smtp:UseTls"], out var tls);
            var port = int.TryParse(config["Smtp:Port"], out var p) ? p : 25;
            await smtp.ConnectAsync(config["Smtp:Host"] ?? "localhost", port,
                tls ? SecureSocketOptions.StartTls : SecureSocketOptions.None, ct);
            if (!string.IsNullOrEmpty(config["Smtp:User"]))
                await smtp.AuthenticateAsync(config["Smtp:User"]!, config["Smtp:Password"] ?? "", ct);
            await smtp.SendAsync(msg, ct);
            await smtp.DisconnectAsync(true, ct);
            return true;
        }
        catch (Exception e)
        {
            // Stessa risposta all'utente in ogni caso: l'errore si vede solo nei log, senza l'indirizzo.
            // Né il messaggio né l'eccezione: il testo del server SMTP può contenere l'indirizzo.
            log.LogError("Invio email non riuscito: {Tipo} {Codice}", e.GetType().Name, (e as SmtpCommandException)?.StatusCode.ToString() ?? "-");
            return false;
        }
    }
}
