// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Limbas.Infrastructure.Auth;

/// <summary>La parte di rete e di crittografia di OIDC: discovery (con cache), scambio del code, validazione dell'id_token.</summary>
public sealed class OidcClient(IHttpClientFactory http, TimeProvider clock)
{
    public const string HttpClientName = "oidc";
    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _managers = new();

    private ConfigurationManager<OpenIdConnectConfiguration> Manager(SocialProvider p) => _managers.GetOrAdd(p.Name, _ =>
        new ConfigurationManager<OpenIdConnectConfiguration>(
            $"{p.Authority}/.well-known/openid-configuration",
            new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(http.CreateClient(HttpClientName)) { RequireHttps = !p.AuthorityOverridden }));

    private async Task<OpenIdConnectConfiguration> DiscoverAsync(SocialProvider p, CancellationToken ct)
    {
        var cfg = await Manager(p).GetConfigurationAsync(ct);
        // L'issuer dichiarato deve essere quello atteso: un documento di discovery di altri non vale.
        if (!string.Equals(cfg.Issuer?.TrimEnd('/'), p.Authority, StringComparison.Ordinal))
            throw new InvalidOperationException("issuer_mismatch");
        return cfg;
    }

    public async Task<string> AuthorizationEndpointAsync(SocialProvider p, CancellationToken ct) =>
        (await DiscoverAsync(p, ct)).AuthorizationEndpoint;

    /// <summary>Scambia il code e restituisce l'id_token (non ancora validato).</summary>
    public async Task<string?> ExchangeCodeAsync(SocialProvider p, string code, string redirectUri, string? verifier, CancellationToken ct)
    {
        var cfg = await DiscoverAsync(p, ct);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = p.ClientId,
            ["client_secret"] = p.ClientSecret(clock.GetUtcNow()),
        };
        if (verifier is not null) form["code_verifier"] = verifier;
        using var res = await http.CreateClient(HttpClientName).PostAsync(cfg.TokenEndpoint, new FormUrlEncodedContent(form), ct);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return doc.RootElement.TryGetProperty("id_token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
    }

    /// <summary>Firma (JWKS del discovery), issuer, audience e scadenza. Il nonce lo controlla chi chiama.</summary>
    public async Task<JsonWebToken?> ValidateIdTokenAsync(SocialProvider p, string idToken, CancellationToken ct)
    {
        var handler = new JsonWebTokenHandler();
        for (var attempt = 0; ; attempt++)
        {
            var cfg = await DiscoverAsync(p, ct);
            var result = await handler.ValidateTokenAsync(idToken, new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = cfg.Issuer,
                ValidateAudience = true, ValidAudience = p.ClientId,
                ValidateLifetime = true, RequireExpirationTime = true,
                ValidateIssuerSigningKey = true, RequireSignedTokens = true,
                IssuerSigningKeys = cfg.SigningKeys,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ClockSkew = TimeSpan.FromMinutes(2),
            });
            if (result.IsValid) return (JsonWebToken)result.SecurityToken;
            // Chiave ruotata dal provider: una sola rilettura del JWKS, poi si rinuncia.
            if (attempt == 0 && result.Exception is SecurityTokenSignatureKeyNotFoundException)
            {
                Manager(p).RequestRefresh();
                continue;
            }
            return null;
        }
    }
}
