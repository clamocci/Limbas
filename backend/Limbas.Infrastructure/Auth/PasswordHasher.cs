// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;

namespace Limbas.Infrastructure.Auth;

/// <summary>
/// PBKDF2-HMAC-SHA256 con sale casuale per utente. Il formato porta con sé algoritmo e parametri
/// (`pbkdf2-sha256$iterazioni$sale$hash`, base64), così si possono alzare dopo: chi entra con parametri più vecchi
/// viene riscritto con quelli di adesso (<see cref="NeedsRehash"/>). Confronto a tempo costante.
/// </summary>
public static class PasswordHasher
{
    public const string Algorithm = "pbkdf2-sha256";
    public const int Iterations = 600_000;
    public const int SaltBytes = 16;
    public const int HashBytes = 32;
    /// <summary>Un formato scritto da un'altra macchina con troppe iterazioni non deve diventare un modo di tenere occupato il processore.</summary>
    private const int MaxAcceptedIterations = 5_000_000;

    public static string Hash(string password, int iterations = Iterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt, iterations, HashBytes);
        return $"{Algorithm}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string? stored)
    {
        if (!TryParse(stored, out var iterations, out var salt, out var expected)) return false;
        return CryptographicOperations.FixedTimeEquals(Derive(password, salt, iterations, expected.Length), expected);
    }

    public static bool NeedsRehash(string stored) =>
        !TryParse(stored, out var iterations, out _, out var hash) || iterations < Iterations || hash.Length < HashBytes;

    /// <summary>Un hash vero ma di una password che nessuno conosce: per un utente sconosciuto si fa lo stesso lavoro, così il tempo non lo tradisce.</summary>
    public static readonly string Decoy = Hash(Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));

    private static byte[] Derive(string password, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, length);

    private static bool TryParse(string? stored, out int iterations, out byte[] salt, out byte[] hash)
    {
        iterations = 0; salt = []; hash = [];
        var parts = (stored ?? "").Split('$');
        if (parts.Length != 4 || parts[0] != Algorithm || !int.TryParse(parts[1], out iterations)
            || iterations is < 1 or > MaxAcceptedIterations) return false;
        try { salt = Convert.FromBase64String(parts[2]); hash = Convert.FromBase64String(parts[3]); }
        catch (FormatException) { return false; }
        return salt.Length >= 8 && hash.Length >= 16;
    }
}

/// <summary>Le regole di password e username, in un posto solo (il sito le ripete per comodità, ma decide il server).</summary>
public static class CredentialRules
{
    public const int PasswordMin = 10, PasswordMax = 128, UsernameMin = 3, UsernameMax = 30;

    /// <summary>Le più usate, in minuscolo; chi le scrive in un'altra forma (maiuscole) è rifiutato lo stesso. Solo quelle lunghe almeno quanto il minimo.</summary>
    private static readonly HashSet<string> Banal = new(StringComparer.Ordinal)
    {
        "1234567890", "12345678910", "123456789012", "0123456789", "0987654321", "9876543210", "1111111111", "0000000000", "1234512345",
        "password", "password1", "password12", "password123", "password1234", "passw0rd123", "qwertyuiop", "qwertyuiop1", "qwerty1234", "qwerty12345", "qwertyqwerty",
        "asdfghjkl1", "asdfghjkl", "asdfasdfasdf", "iloveyou12", "iloveyou123", "letmein123", "welcome123", "admin12345", "administrator", "abcdefghij", "abc1234567", "abcd123456",
        "limbas1234", "limbas12345", "limbaslimbas", "sardegna123", "sardegna1234", "sardegnasardegna", "ciaociao12", "ciaociao123", "ciaobello1", "forzaitalia", "juventus123", "milan12345", "inter123456",
        "monkey1234", "dragon1234", "football123", "baseball123", "trustno1234", "mypassword", "mypassword1", "changeme123", "p@ssw0rd12", "p@ssword123",
    };

    /// <summary>Nessun errore = <c>null</c>; altrimenti un codice chiuso.</summary>
    public static string? CheckPassword(string? password, string? username, string? email)
    {
        var p = password ?? "";
        if (p.Length < PasswordMin) return "password_too_short";
        if (p.Length > PasswordMax) return "password_too_long";
        var low = p.ToLowerInvariant();
        if (Banal.Contains(low) || low.Distinct().Count() == 1) return "password_too_common";
        if (!string.IsNullOrEmpty(username) && low == username.ToLowerInvariant()) return "password_like_identity";
        if (!string.IsNullOrEmpty(email) && (low == email.ToLowerInvariant() || low == email.ToLowerInvariant().Split('@')[0])) return "password_like_identity";
        return null;
    }

    /// <summary>Il nome scritto, ripulito: minuscolo e senza spazi ai lati; <c>null</c> se non è valido.</summary>
    public static string? NormalizeUsername(string? raw)
    {
        var u = (raw ?? "").Trim().ToLowerInvariant();
        if (u.Length is < UsernameMin or > UsernameMax) return null;
        foreach (var c in u) if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-')) return null;
        return u;
    }
}
