// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Limbas.Infrastructure.Audio;

public record AudioResult(string? Error, int DurationMs = 0);

/// <summary>
/// Ogni voce si riscrive sul server in un solo formato, MP3 mono: lo leggono tutti i browser (Safari registra in MP4/AAC,
/// Chrome e Firefox in WebM/Opus), la codifica toglie i metadati e quello che si salva è per forza audio.
/// Il tipo si decide dai primi byte del file, mai da ciò che dichiara il browser.
/// </summary>
public class AudioConverter(IConfiguration config, ILogger<AudioConverter> log)
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxSeconds = 15;
    /// <summary>La lettura di una poesia («Cultura») può durare di più: 3 minuti e 10 MB.</summary>
    public const int ReadingMaxBytes = 10 * 1024 * 1024;
    public const int ReadingMaxSeconds = 180;
    /// <summary>Il registratore del browser si ferma a 15 secondi, con qualche decimo di ritardo.</summary>
    private const int ToleranceMs = 500;
    private const int MinMs = 300;
    /// <summary>Quante conversioni insieme, e quanto si aspetta il proprio turno prima di dire «occupato».</summary>
    private readonly SemaphoreSlim _gate = new(config.GetValue("Audio:Parallel", 2));
    private readonly TimeSpan _wait = TimeSpan.FromSeconds(config.GetValue("Audio:WaitSeconds", 15));

    /// <summary>Il demuxer di ffmpeg per questi byte, o null se non è un formato ammesso.</summary>
    public static string? Sniff(ReadOnlySpan<byte> b) =>
        b.Length < 12 ? null
        : b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3 ? "matroska"
        : b[..4].SequenceEqual("OggS"u8) ? "ogg"
        : b[4..8].SequenceEqual("ftyp"u8) ? "mov"
        : b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WAVE"u8) ? "wav"
        : null;

    /// <summary>L'audio passa dallo stream al file di lavoro senza copie intere in memoria.</summary>
    public async Task<AudioResult> ConvertAsync(Stream input, string outputPath, CancellationToken ct, long maxBytes = MaxBytes, int maxSeconds = MaxSeconds)
    {
        if (input.Length > maxBytes) return new("too_big");
        var head = new byte[12];
        var read = await input.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        if (Sniff(head.AsSpan(0, read)) is not { } format) return new("unsupported_type");

        if (!await _gate.WaitAsync(_wait, ct)) return new("busy");
        var source = Path.Combine(Path.GetTempPath(), "limbas-" + Guid.NewGuid().ToString("N"));
        var done = false;
        try
        {
            await using (var file = File.Create(source))
            {
                await file.WriteAsync(head.AsMemory(0, read), ct);
                await input.CopyToAsync(file, ct);
            }
            // Si legge solo quel file, con quel demuxer; si taglia poco oltre il massimo, così chi è più lungo si riconosce.
            var (code, _) = await RunAsync(config["Audio:Ffmpeg"] ?? "ffmpeg",
                ["-hide_banner", "-loglevel", "error", "-nostdin", "-max_alloc", "67108864", "-threads", "1", "-protocol_whitelist", "file", "-f", format, "-i", source,
                 "-map", "0:a:0", "-vn", "-t", (maxSeconds + 1).ToString(CultureInfo.InvariantCulture), "-ac", "1", "-ar", "44100",
                 "-b:a", "64k", "-map_metadata", "-1", "-f", "mp3", "-y", outputPath], ct);
            if (code != 0) return new("unreadable");

            var (probe, text) = await RunAsync(config["Audio:Ffprobe"] ?? "ffprobe",
                ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", outputPath], ct);
            if (probe != 0 || !double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)) return new("unreadable");
            var ms = (int)Math.Round(seconds * 1000);
            if (ms < MinMs) return new("too_short");
            if (ms > maxSeconds * 1000 + ToleranceMs) return new("too_long");
            done = true;
            return new(null, ms);
        }
        finally
        {
            _gate.Release();
            File.Delete(source);
            if (!done && File.Exists(outputPath)) File.Delete(outputPath);
        }
    }

    private async Task<(int, string)> RunAsync(string file, string[] args, CancellationToken ct)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"{file} non parte.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            if (process.ExitCode != 0) log.LogInformation("{Programma} ha rifiutato un file (codice {Codice}): {Errore}", Path.GetFileName(file), process.ExitCode, (await error).Split('\n')[0]);
            return (process.ExitCode, await output);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            if (ct.IsCancellationRequested) throw;
            return (-1, "");
        }
    }
}
