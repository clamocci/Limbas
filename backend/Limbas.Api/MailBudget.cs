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
/// I tetti sulla posta che parte dal sito: tre conti orari separati, ciascuno unico per tutti i chiamanti. I limiti per IP non bastano:
/// chi cambia IP potrebbe comunque far scrivere a indirizzi scelti da lui. I conti sono separati perché i moduli anonimi
/// (Contatti, «Diventa curatore») non devono poter togliere posta all'accesso, né le registrazioni alle nuove password.
/// Su registrazioni e moduli c'è anche una quota per client (`RateLimits:MailPerIpPerHour`, `RateLimits:FormMailPerIpPerHour`), che si riduce
/// a un decimo quando il conto di tutti è oltre la metà: così pochi indirizzi non lo esauriscono. Il conto delle nuove password si consuma solo quando il messaggio parte davvero.
/// Il tetto per destinatario esiste già in `AuthService` (5 messaggi l'ora per indirizzo, nel database): non lo si ripete qui.
/// </summary>
public sealed class MailBudget(IConfiguration config, TimeProvider clock)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private const int MaxClients = 10_000;
    // Senza un valore proprio la quota è 20 per le registrazioni (una classe dietro un solo indirizzo) e 5 per i moduli, o un ventesimo del conto
    // di tutti se è di più: chi alza il conto per le prove alza anche la quota.
    private readonly Shared _registration = new(Read(config, "RateLimits:MailPerHour", 200),
        Read(config, "RateLimits:MailPerIpPerHour", Math.Max(20, Read(config, "RateLimits:MailPerHour", 200) / 20)));
    private readonly Shared _forms = new(Read(config, "RateLimits:FormMailPerHour", 100),
        Read(config, "RateLimits:FormMailPerIpPerHour", Math.Max(5, Read(config, "RateLimits:FormMailPerHour", 100) / 20)));
    private readonly Counter _reset = new(Read(config, "RateLimits:MailPerHour", 200));

    private static int Read(IConfiguration config, string key, int fallback) => int.TryParse(config[key], out var n) ? n : fallback;

    /// <summary>Consuma un invio dal tetto delle registrazioni; falso se è esaurita la quota del client o il conto di tutti (il chiamante risponde 429).</summary>
    public bool TryRegistration(string client) => _registration.TryTake(client, clock.GetUtcNow());

    /// <summary>Consuma un invio dal tetto delle nuove password; falso se è esaurito (il messaggio non parte, la risposta non cambia).</summary>
    public bool TryReset() => _reset.TryTake(clock.GetUtcNow());

    /// <summary>Rende l'invio preso con <see cref="TryReset"/> quando il messaggio non è partito.</summary>
    public void ReturnReset() => _reset.Return();

    /// <summary>Consuma un invio dal tetto dei moduli (Contatti, candidature, insieme); falso se è esaurita la quota del client o il conto di tutti (il chiamante risponde 429).</summary>
    public bool TryForms(string client) => _forms.TryTake(client, clock.GetUtcNow());

    /// <summary>Un conto orario di tutti con una quota per client.</summary>
    private sealed class Shared(int perHour, int perClient)
    {
        private readonly Dictionary<string, int> _clients = new(StringComparer.Ordinal);
        private DateTimeOffset _start;
        private int _total;

        public bool TryTake(string client, DateTimeOffset now)
        {
            lock (_clients)
            {
                if (now - _start >= Window) { _start = now; _total = 0; _clients.Clear(); }
                if (_total >= perHour) return false;
                // Senza indirizzo del client («?») non c'è una quota da dare a qualcuno: vale solo il conto di tutti.
                var used = _clients.GetValueOrDefault(client);
                var quota = _total >= perHour / 2 ? Math.Max(1, perClient / 10) : perClient;
                if (client != "?" && used >= quota) return false;
                _total++;
                // La memoria resta limitata: i client non possono essere più degli invii, e gli invii più del conto di tutti.
                if (_clients.Count < MaxClients) _clients[client] = used + 1;
                return true;
            }
        }
    }

    private sealed class Counter(int perHour)
    {
        private readonly object _lock = new();
        private DateTimeOffset _start;
        private int _count;

        public void Return()
        {
            lock (_lock)
                if (_count > 0) _count--;
        }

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
