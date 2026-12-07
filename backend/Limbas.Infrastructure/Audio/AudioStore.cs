// SPDX-License-Identifier: AGPL-3.0-or-later
using Microsoft.Extensions.Configuration;

namespace Limbas.Infrastructure.Audio;

/// <summary>
/// I file delle voci, su un volume proprio (`Audio:StoragePath`) e mai fra i file statici: si leggono solo attraverso l'API.
/// Il nome è casuale e lo sceglie il server.
/// </summary>
public class AudioStore(IConfiguration config)
{
    public string Root => config["Audio:StoragePath"] is { Length: > 0 } p ? p : throw new InvalidOperationException("Manca Audio:StoragePath.");

    public static string NewName() => Guid.NewGuid().ToString("N") + ".mp3";

    public string PathOf(string name)
    {
        Directory.CreateDirectory(Root);
        return Path.Combine(Root, Path.GetFileName(name));
    }

    public Stream? Open(string? name) => name is null || !File.Exists(PathOf(name)) ? null : File.OpenRead(PathOf(name));

    public void Delete(string? name)
    {
        if (name is null) return;
        var path = PathOf(name);
        if (File.Exists(path)) File.Delete(path);
    }
}
