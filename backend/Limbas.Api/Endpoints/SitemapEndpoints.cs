// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Concurrent;
using System.Globalization;
using System.Security;
using System.Text;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Limbas.Api.Endpoints;

/// <summary>
/// La mappa delle pagine delle parole (`/sitemap-parole.xml`): solo quelle con almeno una forma approvata, con lo stesso indirizzo che
/// la pagina dichiara `canonical` (web/src/lib/indirizzi.ts e seo-pagina.ts). Se farla vedere lo decide il proxy, come per la sitemap
/// statica (deploy/caddy/riservato.caddy). Fuori dal tetto delle letture pubbliche (un motore non deve trovarla chiusa), ha un tetto suo; il file resta in memoria.
/// Niente `lastmod`: rimozioni e voci cambiano la pagina senza lasciare una data che valga per tutta la pagina.
/// </summary>
public static class SitemapEndpoints
{
    public const string Route = "/sitemap-parole.xml";
    /// <summary>L'indirizzo dei `canonical`: lo stesso di `site` in web/astro.config.mjs (lo controlla web/test/indicizzazione.test.mjs).</summary>
    public const string Site = "https://limbas.app";
    /// <summary>Il massimo di indirizzi in un file (protocollo delle sitemap); oltre, `/sitemap-parole.xml` diventa un indice.</summary>
    public const int MaxUrls = 50_000;
    /// <summary>Secondi di cache in memoria (`Public:SitemapCacheSeconds`, 0 = niente cache).</summary>
    public const int CacheSecondsDefault = 3600;
    private const string Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    /// <summary>La rotta ha un tetto suo, largo per un motore di ricerca e stretto per chi la chiede a raffica.</summary>
    public const string Policy = "sitemap";
    /// <summary>Un solo calcolo per volta: senza, dopo ogni svuotamento ogni richiesta in arrivo rifarebbe la stessa query.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Gli indirizzi e i file già scritti, uno per `?pagina=` chiesta: l'XML non si rifà a ogni richiesta.</summary>
    private sealed record Snapshot(List<string> Urls, ConcurrentDictionary<int, byte[]> Files);

    public static void MapSitemap(this IEndpointRouteBuilder app) =>
        app.MapMethods(Route, ["GET", "HEAD"], async (string? pagina, HttpContext ctx, LimbasDb db, IMemoryCache cache, IConfiguration config, CancellationToken ct) =>
        {
            var seconds = int.TryParse(config["Public:SitemapCacheSeconds"], out var s) ? s : CacheSecondsDefault;
            var snapshot = seconds > 0
                ? await Cached(db, cache, TimeSpan.FromSeconds(seconds), ct)
                : new Snapshot(await Urls(db, ct), new());
            var file = File(snapshot, pagina);
            if (file is null) return Results.NotFound();
            ctx.Response.Headers.CacheControl = $"public, max-age={Math.Max(seconds, 0)}";
            return Results.Bytes(file, "application/xml; charset=utf-8");
        }).RequireRateLimiting(Policy);

    /// <summary>
    /// La chiave porta la generazione del catalogo (`PublicEndpoints.Forget`), letta prima della query: un elenco calcolato mentre una
    /// parola veniva tolta finisce sotto la chiave vecchia e non lo legge più nessuno.
    /// </summary>
    private static async Task<Snapshot> Cached(LimbasDb db, IMemoryCache cache, TimeSpan life, CancellationToken ct)
    {
        if (cache.TryGetValue(PublicEndpoints.CatalogKey("sitemap", "parole"), out Snapshot? found) && found is not null) return found;
        await Gate.WaitAsync(ct);
        try
        {
            var key = PublicEndpoints.CatalogKey("sitemap", "parole");
            if (cache.TryGetValue(key, out found) && found is not null) return found;
            found = new Snapshot(await Urls(db, ct), new());
            cache.Set(key, found, life);
            return found;
        }
        finally { Gate.Release(); }
    }

    private static byte[]? File(Snapshot snapshot, string? pagina)
    {
        // 0 è `/sitemap-parole.xml` senza parametro; si tengono solo le fette che esistono.
        var n = 0;
        if (pagina is not null && (!int.TryParse(pagina, out n) || n < 1)) return null;
        if (snapshot.Files.TryGetValue(n, out var file)) return file;
        var xml = Render(snapshot.Urls, pagina is null ? null : n.ToString(CultureInfo.InvariantCulture));
        return xml is null ? null : snapshot.Files.GetOrAdd(n, Encoding.UTF8.GetBytes(xml));
    }

    /// <summary>
    /// L'indirizzo di una parola come lo scrive il sito: `encodeURIComponent` e poi `new URL`. Rispetto a `Uri.EscapeDataString`
    /// restano in chiaro `! ( ) *`; l'apostrofo è `%27` in entrambi. Casi condivisi col sito: test-vettori/indirizzi-parole.json.
    /// </summary>
    public static string WordUrl(string text, bool local) =>
        $"{Site}/parola/?{(local ? 's' : 'p')}=" + Uri.EscapeDataString(text)
            .Replace("%21", "!").Replace("%28", "(").Replace("%29", ")").Replace("%2A", "*");

    /// <summary>L'elenco intero se sta in un file; altrimenti l'indice, e con `?pagina=N` la fetta. Null: la pagina chiesta non c'è.</summary>
    public static string? Render(IReadOnlyList<string> urls, string? pagina, int max = MaxUrls)
    {
        var pages = Math.Max(1, (urls.Count + max - 1) / max);
        if (pagina is null)
            return pages == 1
                ? Xml("urlset", "url", urls)
                : Xml("sitemapindex", "sitemap", Enumerable.Range(1, pages).Select(n => $"{Site}{Route}?pagina={n}"));
        return int.TryParse(pagina, out var n) && n >= 1 && n <= pages && pages > 1
            ? Xml("urlset", "url", urls.Skip((n - 1) * max).Take(max))
            : null;
    }

    private static string Xml(string root, string item, IEnumerable<string> urls)
    {
        var sb = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<{root} xmlns=\"{Ns}\">\n");
        foreach (var u in urls) sb.Append($"  <{item}><loc>{SecurityElement.Escape(u)}</loc></{item}>\n");
        return sb.Append($"</{root}>\n").ToString();
    }

    /// <summary>
    /// Le stesse condizioni di `/v1/word`: parola attiva dell'archivio o locale con almeno una forma approvata (una proposta in attesa,
    /// rifiutata, ritirata, superata o tolta non basta), e scritta come quella rotta la cercherebbe (altrimenti la pagina non si apre).
    /// </summary>
    private static async Task<List<string>> Urls(LimbasDb db, CancellationToken ct)
    {
        var words = await db.Units.AsNoTracking()
            .Where(u => (u.ProjectId == PublicEndpoints.ArchiveId || u.ProjectId == WordProjects.LocalId) && u.Active
                && db.Proposals.Any(p => p.UnitId == u.Id && p.Status == ProposalStatus.Approved))
            .Select(u => new { u.Text, Local = u.ProjectId == WordProjects.LocalId })
            .Distinct().ToListAsync(ct);
        return words.Where(w => Reachable(w.Text, w.Local))
            .Select(w => WordUrl(w.Text, w.Local))
            .Order(StringComparer.Ordinal).ToList();
    }

    private static bool Reachable(string text, bool local)
    {
        if (text.Length is 0 or > PublicEndpoints.QueryMax) return false;
        var asked = Application.TextRules.Normalize(text.Trim());
        return text == (local ? asked.ToLowerInvariant() : asked);
    }
}
