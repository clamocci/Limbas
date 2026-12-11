// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Text.Json;
using Limbas.Infrastructure.Auth;

namespace Limbas.Tests;

/// <summary>`next` dell'accesso: gli stessi casi del gate e del sito (test-vettori/prossimo.json).</summary>
public class ProssimoTests
{
    public static TheoryData<string, string?, string> Vettori()
    {
        var dati = new TheoryData<string, string?, string>();
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vettori", "prossimo.json")));
        foreach (var v in doc.RootElement.EnumerateArray())
        {
            var input = v.GetProperty("input");
            dati.Add(v.GetProperty("nome").GetString()!, input.ValueKind == JsonValueKind.Null ? null : input.GetString(), v.GetProperty("atteso").GetString()!);
        }
        return dati;
    }

    [Fact]
    public void I_vettori_sono_almeno_trenta() => Assert.True(Vettori().Count >= 30);

    [Theory]
    [MemberData(nameof(Vettori))]
    public void Next_come_negli_altri_due(string nome, string? input, string atteso)
    {
        _ = nome;
        var r = SocialLoginService.SafeNext(input);
        Assert.Equal(atteso, r);
        // Risolto da un browser resta sullo stesso sito e il percorso non comincia con due barre.
        var u = new Uri(new Uri("https://x.invalid"), r);
        Assert.Equal("x.invalid", u.Host);
        Assert.False(u.AbsolutePath.StartsWith("//", StringComparison.Ordinal));
    }

    [Fact]
    public void Next_troppo_lungo_ripiega_sulla_home() => Assert.Equal("/", SocialLoginService.SafeNext("/" + new string('a', 600)));
}
