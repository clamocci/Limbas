// SPDX-License-Identifier: AGPL-3.0-or-later
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Limbas.Infrastructure.Auth;

/// <summary>Un provider OIDC configurato per intero.</summary>
public sealed record SocialProvider(string Name, string Authority, string ClientId, string ClientSecret, bool AuthorityOverridden,
    bool StrictIssuer = true, string? BackchannelBase = null);

/// <summary>
/// Legge `Auth:Macondo:*`. Il provider non configurato per intero non c'è: l'app parte lo stesso, senza il suo bottone.
/// Macondo è un provider nostro: `Authority` è obbligatoria (fuori da Development e Test dev'essere https) e in Development e Test l'issuer è quello dichiarato dal suo discovery (in locale ha un indirizzo diverso da quello di lettura); in produzione deve coincidere con l'Authority e tutti gli endpoint sono https.
/// `Auth:Macondo:BackchannelBase` (solo Development e Test) fa parlare il server con Macondo a un altro indirizzo (es. dal contenitore verso l'host); l'authorize resta all'indirizzo pubblico.
/// </summary>
public sealed class SocialConfig
{
    public static readonly string[] Names = ["macondo"];

    public IReadOnlyDictionary<string, SocialProvider> Providers { get; }

    public SocialConfig(IConfiguration config, IHostEnvironment env)
    {
        var found = new Dictionary<string, SocialProvider>();
        var macondo = ReadMacondo(config.GetSection("Auth:Macondo"), env.IsDevelopment() || env.IsEnvironment("Test"));
        if (macondo is not null) found["macondo"] = macondo;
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
        return new("macondo", authority, clientId, secret, AuthorityOverridden: devOrTest,
            StrictIssuer: !devOrTest, BackchannelBase: string.IsNullOrEmpty(backchannel) ? null : backchannel);
    }
}
