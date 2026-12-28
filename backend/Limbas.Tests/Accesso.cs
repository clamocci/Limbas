// SPDX-License-Identifier: AGPL-3.0-or-later
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace Limbas.Tests;

/// <summary>Il giro di accesso dei test: registrazione, link di conferma letto dalla posta, conferma. Il client resta entrato (cookie di sessione).</summary>
public static class Accesso
{
    public const string Password = "una-password-lunga-per-le-prove";

    /// <summary>«Password dimenticata» si lavora dopo la risposta: prima di guardare la posta si aspetta che la fila sia vuota.</summary>
    public static Task PostaFatta(this WebApplicationFactory<Program> f) => f.Services.GetRequiredService<Limbas.Api.PasswordResetQueue>().WhenIdleAsync();

    /// <summary>«Approva» come fa il sito dello staff: prima legge il contributo e rimanda la versione del testo che ha visto.</summary>
    public static async Task<HttpResponseMessage> ApproveCulture(this HttpClient curator, string id, object? body = null)
    {
        var json = JsonSerializer.SerializeToNode(body ?? new { }, JsonSerializerOptions.Web)!.AsObject();
        var detail = await curator.GetAsync($"/v1/review/culture/{id}");
        if (detail.IsSuccessStatusCode) json["updatedAt"] = (await detail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("updatedAt").GetString();
        return await curator.PostAsJsonAsync($"/v1/review/culture/{id}/approve", json);
    }

    public static string NuovoUsername() => "u" + Guid.NewGuid().ToString("N")[..12];

    public static string TokenDi(CapturingEmailSender mail, string email, string percorso = "/entra/conferma/")
    {
        var body = mail.Sent.Last(m => m.To == email && m.Body.Contains(percorso)).Body;
        return Regex.Match(body, @"token=(lnk_[A-Za-z0-9_\-]+)").Groups[1].Value;
    }

    /// <summary>Registra l'indirizzo (con un username nuovo, se non si dice) e conferma col link: ritorna lo username.</summary>
    public static async Task<string> EntraAsync(HttpClient c, CapturingEmailSender mail, string email, string? username = null, string password = Password)
    {
        username ??= NuovoUsername();
        var reg = await c.PostAsJsonAsync("/v1/auth/register", new { email, username, password, acceptTerms = true, over14 = true });
        Assert.Equal(HttpStatusCode.Accepted, reg.StatusCode);
        var token = TokenDi(mail, email);
        Assert.NotEmpty(token);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/confirm", new { token, password })).StatusCode);
        // Il link non apre la sessione: si entra con username e password.
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/v1/auth/login", new { identifier = username, password })).StatusCode);
        return username;
    }
}
