// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Sockets;

namespace Limbas.Api;

/// <summary>
/// La chiave con cui i limiti per IP raggruppano i client: l'indirizzo, ma per IPv6 solo il prefisso /64
/// (un singolo abbonato ne ha a milioni, e cambiare l'ultima parte non deve azzerare il limite).
/// </summary>
public static class ClientKey
{
    public static string Of(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is null) return "?";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}

/// <summary>
/// Il tetto sulla posta che parte dal sito (registrazione, «password dimenticata», contatto): un conto orario
/// unico per tutti i chiamanti. I limiti per IP non bastano: chi cambia IP potrebbe comunque far scrivere a indirizzi
/// scelti da lui. Il tetto per destinatario esiste già in `AuthService` (5 messaggi l'ora per indirizzo, nel database,
/// risposta neutra uguale): non lo si ripete qui.
/// </summary>
public sealed class MailBudget(IConfiguration config, TimeProvider clock)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private readonly int _perHour = int.TryParse(config["RateLimits:MailPerHour"], out var n) ? n : 200;
    private readonly object _lock = new();
    private DateTimeOffset _globalStart;
    private int _globalCount;

    /// <summary>Consuma un invio dal tetto globale; falso se è esaurito (il chiamante risponde 429).</summary>
    public bool TryGlobal()
    {
        lock (_lock)
        {
            var now = clock.GetUtcNow();
            if (now - _globalStart >= Window) { _globalStart = now; _globalCount = 0; }
            if (_globalCount >= _perHour) return false;
            _globalCount++;
            return true;
        }
    }
}
