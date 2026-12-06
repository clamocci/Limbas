// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Application;

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string textBody, CancellationToken ct);
}
