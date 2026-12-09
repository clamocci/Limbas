// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Limbas.Infrastructure.Images;

public record ImageResult(string? Error);

/// <summary>
/// Ogni immagine di profilo si riscrive sul server in un solo formato, un JPEG quadrato di 256 px: il file del browser non si salva mai com'è.
/// Il tipo si decide dai primi byte (JPEG, PNG o WebP), mai da ciò che dichiara chi lo manda; la ricodifica toglie ogni metadato
/// (posizione GPS compresa), le trasparenze si appoggiano sul fondo del sito e di un'animazione resta solo il primo fotogramma.
/// Come per le voci, il lavoro lo fa ffmpeg, che c'è già nel contenitore dell'API.
/// </summary>
public class AvatarConverter(IConfiguration config, ILogger<AvatarConverter> log)
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int Side = 256;
    private readonly SemaphoreSlim _gate = new(config.GetValue("Avatars:Parallel", 2));
    private readonly TimeSpan _wait = TimeSpan.FromSeconds(config.GetValue("Avatars:WaitSeconds", 15));

    /// <summary>Il demuxer di ffmpeg per questi byte, o null se non è un formato ammesso.</summary>
    public static string? Sniff(ReadOnlySpan<byte> b) =>
        b.Length < 12 ? null
        : b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "jpeg_pipe"
        : b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? "png_pipe"
        : b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8) ? "webp_pipe"
        : null;

    public async Task<ImageResult> ConvertAsync(Stream input, string outputPath, CancellationToken ct)
    {
        if (input.Length > MaxBytes) return new("too_big");
        var head = new byte[12];
        var read = await input.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        if (Sniff(head.AsSpan(0, read)) is not { } format) return new("unsupported_type");

        if (!await _gate.WaitAsync(_wait, ct)) return new("busy");
        var source = Path.Combine(Path.GetTempPath(), "limbas-img-" + Guid.NewGuid().ToString("N"));
        var done = false;
        try
        {
            await using (var file = File.Create(source))
            {
                await file.WriteAsync(head.AsMemory(0, read), ct);
                await input.CopyToAsync(file, ct);
            }
            // Si legge solo quel file, con quel demuxer, con un tetto alla memoria (contro le immagini «bomba» di milioni di pixel);
            // l'immagine si ingrandisce fino a coprire il quadrato e si taglia al centro, poi si appoggia sul fondo del sito.
            var s = Side.ToString();
            var filter = $"[0:v]scale={s}:{s}:force_original_aspect_ratio=increase,crop={s}:{s},format=rgba[fg];"
                       + $"color=c=0xF7F4EE:s={s}x{s}[bg];[bg][fg]overlay=shortest=1,format=yuvj420p[out]";
            var info = new ProcessStartInfo(config["Avatars:Ffmpeg"] ?? config["Audio:Ffmpeg"] ?? "ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in new[]
            {
                "-hide_banner", "-loglevel", "error", "-nostdin", "-max_alloc", "134217728", "-threads", "1", "-protocol_whitelist", "file",
                "-f", format, "-i", source, "-filter_complex", filter, "-map", "[out]", "-frames:v", "1", "-map_metadata", "-1", "-an",
                "-c:v", "mjpeg", "-q:v", "3", "-fflags", "+bitexact", "-flags:v", "+bitexact", "-f", "image2", "-y", outputPath,
            }) info.ArgumentList.Add(a);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("ffmpeg non parte.");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            try
            {
                var error = process.StandardError.ReadToEndAsync(limit.Token);
                _ = process.StandardOutput.ReadToEndAsync(limit.Token);
                await process.WaitForExitAsync(limit.Token);
                if (process.ExitCode != 0)
                {
                    log.LogInformation("ffmpeg ha rifiutato un'immagine (codice {Codice}): {Errore}", process.ExitCode, (await error).Split('\n')[0]);
                    return new("unreadable");
                }
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                if (ct.IsCancellationRequested) throw;
                return new("unreadable");
            }
            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0) return new("unreadable");
            done = true;
            return new(null);
        }
        finally
        {
            _gate.Release();
            File.Delete(source);
            if (!done && File.Exists(outputPath)) File.Delete(outputPath);
        }
    }
}
