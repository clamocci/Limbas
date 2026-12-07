// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Limbas.Tests;

/// <summary>Un provider OIDC finto su una porta effimera: discovery, JWKS e token, con id_token RS256 firmati da una chiave nota al test.</summary>
public sealed class FakeOidcProvider : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RSA _other = RSA.Create(2048);          // per le firme sbagliate
    private readonly ConcurrentDictionary<string, string> _codes = new();
    public string BaseUrl { get; }
    /// <summary>Ritardo del token endpoint, per provare il timeout.</summary>
    public TimeSpan TokenDelay { get; set; }
    public ConcurrentBag<Dictionary<string, string>> TokenRequests { get; } = [];
    public string Issuer(string name) => $"{BaseUrl}/{name}";

    private FakeOidcProvider(WebApplication app, string baseUrl) { _app = app; BaseUrl = baseUrl; }

    public static async Task<FakeOidcProvider> StartAsync()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        var app = b.Build();
        var self = new Holder();
        app.MapGet("/{name}/.well-known/openid-configuration", (string name) => Results.Json(new
        {
            issuer = self.P!.Issuer(name),
            authorization_endpoint = self.P.Issuer(name) + "/authorize",
            token_endpoint = self.P.Issuer(name) + "/token",
            jwks_uri = self.P.Issuer(name) + "/jwks",
            response_types_supported = new[] { "code" },
            subject_types_supported = new[] { "public" },
            id_token_signing_alg_values_supported = new[] { "RS256" },
        }));
        app.MapGet("/{name}/jwks", (string name) =>
        {
            var p = self.P!._rsa.ExportParameters(false);
            return Results.Json(new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = "k1", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) } } });
        });
        app.MapPost("/{name}/token", async (string name, HttpRequest req) =>
        {
            var f = (await req.ReadFormAsync()).ToDictionary(x => x.Key, x => x.Value.ToString());
            if (self.P!.TokenDelay > TimeSpan.Zero) await Task.Delay(self.P.TokenDelay);
            f["_provider"] = name;
            self.P!.TokenRequests.Add(f);
            return f.TryGetValue("code", out var code) && self.P._codes.TryRemove(code, out var idToken)
                ? Results.Json(new { access_token = "x", token_type = "Bearer", id_token = idToken })
                : Results.Json(new { error = "invalid_grant" }, statusCode: 400);
        });
        await app.StartAsync();
        var p = new FakeOidcProvider(app, app.Urls.First().TrimEnd('/'));
        self.P = p;
        return p;
    }

    private sealed class Holder { public FakeOidcProvider? P; }

    public sealed record Claims(string Subject, string? Email, object? EmailVerified, string Nonce)
    {
        public string? Audience { get; init; }
        public bool WrongSignature { get; init; }
        public bool Expired { get; init; }
        public string? Hd { get; init; }
    }

    /// <summary>Registra un code che il token endpoint scambierà con un id_token fatto come descritto.</summary>
    public string IssueCode(string provider, string clientId, Claims c)
    {
        var claims = new Dictionary<string, object> { ["sub"] = c.Subject, ["nonce"] = c.Nonce };
        if (c.Email is not null) claims["email"] = c.Email;
        if (c.EmailVerified is not null) claims["email_verified"] = c.EmailVerified;
        if (c.Hd is not null) claims["hd"] = c.Hd;
        var now = DateTime.UtcNow;
        var idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer(provider), Audience = c.Audience ?? clientId,
            Claims = claims,
            IssuedAt = now.AddHours(c.Expired ? -3 : 0), NotBefore = now.AddHours(c.Expired ? -3 : 0), Expires = now.AddHours(c.Expired ? -2 : 1),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(c.WrongSignature ? _other : _rsa) { KeyId = "k1" }, SecurityAlgorithms.RsaSha256),
        });
        var code = "code-" + Guid.NewGuid().ToString("N");
        _codes[code] = idToken;
        return code;
    }

    public async ValueTask DisposeAsync() { await _app.DisposeAsync(); _rsa.Dispose(); _other.Dispose(); }
}
