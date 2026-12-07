// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Limbas.Infrastructure.Auth;

/// <summary>Un provider OIDC configurato per intero. Il segreto di Apple è un JWT firmato al volo, quello di Google una stringa.</summary>
public sealed record SocialProvider(string Name, string Authority, string ClientId, bool UsesPkce, bool FormPost, Func<DateTimeOffset, string> ClientSecret, bool AuthorityOverridden,
    bool StrictIssuer = true, string? BackchannelBase = null);

/// <summary>
/// Legge `Auth:Google:*` e `Auth:Apple:*`. Un provider non configurato per intero non c'è: l'app parte lo stesso, senza il suo bottone.
/// `Auth:{Provider}:Authority` per Google e Apple (per il doppio locale) è ammesso solo in Development e Test: altrove l'avvio fallisce; vuoto vale come assente.
/// Macondo è un provider nostro: `Authority` è obbligatoria ovunque (fuori da Development e Test dev'essere https) e in Development e Test l'issuer è quello dichiarato dal suo discovery (in locale ha un indirizzo diverso da quello di lettura); in produzione deve coincidere con l'Authority e tutti gli endpoint sono https.
/// `Auth:Macondo:BackchannelBase` (solo Development e Test) fa parlare il server con Macondo a un altro indirizzo (es. dal contenitore verso l'host); l'authorize resta all'indirizzo pubblico.
/// </summary>
public sealed class SocialConfig
{
    public const string AppleAuthority = "https://appleid.apple.com";
    public static readonly string[] Names = ["google", "apple", "macondo"];

    public IReadOnlyDictionary<string, SocialProvider> Providers { get; }

    public SocialConfig(IConfiguration config, IHostEnvironment env)
    {
        var found = new Dictionary<string, SocialProvider>();
        var overrideAllowed = env.IsDevelopment() || env.IsEnvironment("Test");

        foreach (var name in Names)
        {
            var section = config.GetSection($"Auth:{name[..1].ToUpperInvariant()}{name[1..]}");
            if (name == "macondo")
            {
                var macondo = ReadMacondo(section, overrideAllowed);
                if (macondo is not null) found[name] = macondo;
                continue;
            }
            // Vuoto o solo spazi (il compose locale lo passa vuoto) vale come assente: si usa l'indirizzo vero del provider.
            var authorityOverride = section["Authority"]?.Trim().TrimEnd('/') is { Length: > 0 } a ? a : null;
            if (authorityOverride is not null && !overrideAllowed)
                throw new InvalidOperationException($"Auth:{name}:Authority si può impostare solo in Development e Test.");
            var overridden = authorityOverride is not null;

            var clientId = section["ClientId"]?.Trim();
            if (string.IsNullOrEmpty(clientId)) continue;

            if (name == "google")
            {
                var secret = section["ClientSecret"]?.Trim();
                if (string.IsNullOrEmpty(secret)) continue;
                found[name] = new("google", authorityOverride ?? "https://accounts.google.com", clientId, UsesPkce: true, FormPost: false, _ => secret, overridden);
            }
            else
            {
                var teamId = section["TeamId"]?.Trim();
                var keyId = section["KeyId"]?.Trim();
                var pem = section["PrivateKey"]?.Replace("\\n", "\n", StringComparison.Ordinal);
                if (string.IsNullOrEmpty(teamId) || string.IsNullOrEmpty(keyId) || string.IsNullOrWhiteSpace(pem) || !IsKey(pem)) continue;
                found[name] = new("apple", authorityOverride ?? AppleAuthority, clientId, UsesPkce: false, FormPost: true,
                    now => AppleClientSecret(teamId, keyId, clientId, pem, now), overridden);
            }
        }
        Providers = found;
    }

    private static SocialProvider? ReadMacondo(IConfigurationSection section, bool devOrTest)
    {
        var authority = section["Authority"]?.Trim().TrimEnd('/');
        var backchannel = section["BackchannelBase"]?.Trim().TrimEnd('/');
        if (!string.IsNullOrEmpty(backchannel) && !devOrTest)
            throw new InvalidOperationException("Auth:Macondo:BackchannelBase si può impostare solo in Development e Test.");
        if (!string.IsNullOrEmpty(backchannel) && !Uri.TryCreate(backchannel, UriKind.Absolute, out _))
            throw new InvalidOperationException("Auth:Macondo:BackchannelBase non è un indirizzo.");
        var clientId = section["ClientId"]?.Trim();
        var secret = section["ClientSecret"]?.Trim();
        if (string.IsNullOrEmpty(authority) || string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(secret)) return null;
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) || (!devOrTest && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("Auth:Macondo:Authority dev'essere un indirizzo https.");
        return new("macondo", authority, clientId, UsesPkce: true, FormPost: false, _ => secret, AuthorityOverridden: devOrTest,
            StrictIssuer: !devOrTest, BackchannelBase: string.IsNullOrEmpty(backchannel) ? null : backchannel);
    }

    private static bool IsKey(string pem)
    {
        try { using var k = ECDsa.Create(); k.ImportFromPem(pem); return true; }
        catch (Exception e) when (e is CryptographicException or ArgumentException) { return false; }
    }

    /// <summary>Il client secret di Apple è un JWT ES256 firmato con la chiave .p8 (qui valido pochi minuti: si rigenera a ogni scambio).</summary>
    private static string AppleClientSecret(string teamId, string keyId, string clientId, string pem, DateTimeOffset now)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(pem);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = teamId,
            Audience = AppleAuthority,
            Subject = new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", clientId)]),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(5).UtcDateTime,
            // Senza CacheSignatureProviders=false il provider in cache resterebbe legato a un `ecdsa` già rilasciato.
            SigningCredentials = new SigningCredentials(
                new ECDsaSecurityKey(ecdsa) { KeyId = keyId, CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } },
                SecurityAlgorithms.EcdsaSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
