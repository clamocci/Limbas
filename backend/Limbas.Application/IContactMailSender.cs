// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Application;

/// <summary>La posta del modulo di contatto: a differenza di <see cref="IEmailSender"/> dice se il messaggio è partito, e porta un Reply-To.</summary>
public interface IContactMailSender
{
    /// <summary>Vero se il server di posta ha accettato il messaggio. Il mittente resta quello configurato; <paramref name="replyTo"/> è chi ha scritto.</summary>
    Task<bool> SendWithReplyToAsync(string to, string subject, string textBody, string replyTo, CancellationToken ct);
}
