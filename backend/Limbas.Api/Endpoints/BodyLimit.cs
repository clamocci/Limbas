// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure.Audio;
using Limbas.Infrastructure.Images;
using Microsoft.AspNetCore.Http.Features;

namespace Limbas.Api.Endpoints;

/// <summary>Il tetto del corpo di una richiesta per una rotta: sostituisce quello di tutte le altre (<see cref="BodyLimits.Default"/>).</summary>
public sealed record BodyLimit(long Bytes);

public static class BodyLimits
{
    /// <summary>Un megabyte: per ogni rotta che riceve solo JSON o piccoli moduli. Lo stesso valore è il tetto globale di Kestrel.</summary>
    public const long Default = 1024 * 1024;
    /// <summary>Il file sorgente di un progetto (Macondo, qualche centinaio di kilobyte): la rotta ha il suo token.</summary>
    public const long Source = 8 * 1024 * 1024;
    /// <summary>Una voce (file audio e campi del modulo).</summary>
    public const long Voice = AudioConverter.MaxBytes + 64 * 1024;
    /// <summary>La lettura di una poesia (file audio e campi del modulo).</summary>
    public const long Reading = AudioConverter.ReadingMaxBytes + 64 * 1024;
    /// <summary>L'immagine del profilo (file e campi del modulo).</summary>
    public const long Avatar = AvatarConverter.MaxBytes + 64 * 1024;

    /// <summary>Il tetto di questa rotta, al posto di quello di tutte le altre.</summary>
    public static TBuilder LimitBody<TBuilder>(this TBuilder builder, long bytes) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new BodyLimit(bytes));
}

/// <summary>
/// Prima di ogni altra cosa (anche dell'autenticazione) un corpo più grande del tetto della rotta si rifiuta con 413, e il tetto si dà a Kestrel
/// perché lo applichi anche a ciò che arriva a pezzi. Il tetto globale è anche in Kestrel (Program.cs): qui sta quello per rotta.
/// </summary>
public class BodyLimitMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        var limit = ctx.GetEndpoint()?.Metadata.GetMetadata<BodyLimit>()?.Bytes ?? BodyLimits.Default;
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature) feature.MaxRequestBodySize = limit;
        if (ctx.Request.ContentLength > limit)
        {
            ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await ctx.Response.WriteAsJsonAsync(new { error = "payload_too_large" });
            return;
        }
        await next(ctx);
    }
}
