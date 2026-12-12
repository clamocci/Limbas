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
/// I tetti sulla posta che parte dal sito: due conti orari separati, ciascuno unico per tutti i chiamanti. I limiti per IP non bastano:
/// chi cambia IP potrebbe comunque far scrivere a indirizzi scelti da lui. I due conti sono separati perché i moduli anonimi
/// (Contatti, «Diventa curatore») non devono poter togliere posta all'accesso (registrazione, «password dimenticata»).
/// Il tetto per destinatario esiste già in `AuthService` (5 messaggi l'ora per indirizzo, nel database): non lo si ripete qui.
/// </summary>
public sealed class MailBudget(IConfiguration config, TimeProvider clock)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private readonly Counter _access = new(Read(config, "RateLimits:MailPerHour", 200));
    private readonly Counter _forms = new(Read(config, "RateLimits:FormMailPerHour", 100));

    private static int Read(IConfiguration config, string key, int fallback) => int.TryParse(config[key], out var n) ? n : fallback;

    /// <summary>Consuma un invio dal tetto dell'accesso (registrazione, password dimenticata); falso se è esaurito (il chiamante risponde 429).</summary>
    public bool TryAccess() => _access.TryTake(clock.GetUtcNow());

    /// <summary>Consuma un invio dal tetto dei moduli (Contatti, candidature); falso se è esaurito (il chiamante risponde 429).</summary>
    public bool TryForms() => _forms.TryTake(clock.GetUtcNow());

    private sealed class Counter(int perHour)
    {
        private readonly object _lock = new();
        private DateTimeOffset _start;
        private int _count;

        public bool TryTake(DateTimeOffset now)
        {
            lock (_lock)
            {
                if (now - _start >= Window) { _start = now; _count = 0; }
                if (_count >= perHour) return false;
                _count++;
                return true;
            }
        }
    }
}

/// <summary>
/// Il testo di una email che parte dai moduli: nome e cognome finiscono nell'oggetto, dove un carattere di controllo
/// (a capo, iniezione di intestazioni) o di formato Unicode (U+202E che inverte il testo, larghezza zero) inganna chi legge.
/// </summary>
public static class MailText
{
    private static bool Hidden(char c) =>
        char.IsControl(c) || c is '\u2028' or '\u2029' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

    /// <summary>Un nome valido: da 1 a `max` caratteri e nessun carattere di controllo (a capo compresi). Quelli di formato si tolgono dall'oggetto (un nome fatto solo di quelli non vale).</summary>
    public static bool ValidName(string s, int max) => s.Length is >= 1 && s.Length <= max && Subject(s).Trim().Length > 0 && !s.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');

    /// <summary>Il testo senza caratteri di controllo né di formato (categorie Cc e Cf, e i separatori di riga e paragrafo).</summary>
    public static string Subject(string s) => new(s.Where(c => !Hidden(c)).ToArray());
}
