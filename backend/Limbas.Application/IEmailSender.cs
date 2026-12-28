// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Application;

public interface IEmailSender
{
    /// <summary>Falso se il messaggio non è partito (l'errore sta nel registro, senza l'indirizzo).</summary>
    Task<bool> SendAsync(string to, string subject, string textBody, CancellationToken ct);
}
