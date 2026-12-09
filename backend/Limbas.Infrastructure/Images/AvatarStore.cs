// SPDX-License-Identifier: AGPL-3.0-or-later
using Microsoft.Extensions.Configuration;

namespace Limbas.Infrastructure.Images;

/// <summary>
/// Le immagini di profilo, su un volume proprio (`Avatars:StoragePath`) e mai fra i file statici: si leggono solo attraverso l'API,
/// che le dà in pubblico solo dove compare il soprannome della persona. Il nome è casuale, lo sceglie il server e cambia a ogni immagine.
/// </summary>
public class AvatarStore(IConfiguration config)
{
    public string Root => config["Avatars:StoragePath"] is { Length: > 0 } p ? p : throw new InvalidOperationException("Manca Avatars:StoragePath.");

    public static string NewKey() => Guid.NewGuid().ToString("N");

    /// <summary>Una chiave è fatta solo di 32 cifre esadecimali: tutto il resto (percorsi compresi) non è mai un file nostro.</summary>
    public static bool IsKey(string? key) => key is { Length: 32 } && key.All(Uri.IsHexDigit);

    public string PathOf(string key)
    {
        if (!IsKey(key)) throw new ArgumentException("Chiave non valida.", nameof(key));
        Directory.CreateDirectory(Root);
        return Path.Combine(Root, key.ToLowerInvariant() + ".jpg");
    }

    public Stream? Open(string? key) => !IsKey(key) || !File.Exists(PathOf(key!)) ? null : File.OpenRead(PathOf(key!));

    /// <summary>Le chiavi dei file del volume che nessuna riga indica più e che non sono recenti (un invio in corso ha il suo file già scritto).</summary>
    public IEnumerable<string> Orphans(ISet<string> known, DateTimeOffset olderThan)
    {
        if (!Directory.Exists(Root)) yield break;
        foreach (var path in Directory.EnumerateFiles(Root, "*.jpg"))
        {
            var key = Path.GetFileNameWithoutExtension(path);
            if (IsKey(key) && !known.Contains(key) && File.GetLastWriteTimeUtc(path) < olderThan.UtcDateTime) yield return key;
        }
    }

    public void Delete(string? key)
    {
        if (!IsKey(key)) return;
        var path = PathOf(key!);
        if (File.Exists(path)) File.Delete(path);
    }
}
