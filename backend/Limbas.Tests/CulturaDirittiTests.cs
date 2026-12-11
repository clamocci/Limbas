// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Application;
using Limbas.Domain;

namespace Limbas.Tests;

/// <summary>I diritti di una poesia: l'anno corrente viene dall'orologio (a Roma), mai da un anno scritto nel codice.</summary>
public class CulturaDirittiTests
{
    private static int Year(string utc) => CulturePeriod.Today(new FixedClock(DateTimeOffset.Parse(utc)).GetUtcNow()).Year;

    [Fact]
    public void Morto_da_piu_di_70_anni_e_libero_esattamente_70_no()
    {
        var now = Year("2026-12-11T10:00:00Z");
        Assert.Equal(2026, now);
        Assert.True(CultureRights.IsFree(1955, now), "71 anni fa");
        Assert.False(CultureRights.IsFree(1956, now), "esattamente 70 anni fa");
        Assert.False(CultureRights.IsFree(1957, now), "69 anni fa");
        Assert.True(CultureRights.IsFree(1800, now));
    }

    [Fact]
    public void Vivo_o_senza_anno_di_morte_non_e_libero() => Assert.False(CultureRights.IsFree(null, 2026));

    [Fact]
    public void L_anno_cambia_con_l_orologio_a_Roma()
    {
        // Il 31 dicembre alle 23:30 UTC a Roma è già il primo gennaio.
        Assert.Equal(2026, Year("2026-12-31T22:30:00Z"));
        Assert.Equal(2027, Year("2026-12-31T23:30:00Z"));
        // Morto nel 1956: libero dal primo gennaio 2027.
        Assert.False(CultureRights.IsFree(1956, Year("2026-12-31T22:30:00Z")));
        Assert.True(CultureRights.IsFree(1956, Year("2026-12-31T23:30:00Z")));
    }

    [Theory]
    [InlineData("autore", 1998, true)]
    [InlineData("erede", 1998, true)]
    [InlineData("permesso", 1998, true)]
    [InlineData("altro", 1998, false)]     // non libero: «altro» non vale
    [InlineData("altro", null, false)]     // anno di morte mancante: non libero
    [InlineData("altro", 1956, false)]     // esattamente 70 anni fa
    [InlineData("altro", 1955, true)]      // 71 anni fa: libero
    [InlineData("autore", 1900, true)]
    [InlineData("zio", 1900, false)]
    [InlineData(null, 1900, false)]
    public void La_relazione_vale_solo_se_la_regola_la_ammette(string? relation, int? died, bool allowed) =>
        Assert.Equal(allowed, CultureRights.Allows(relation, died, 2026));

    [Fact]
    public void La_frase_dei_diritti_dice_fino_a_quando()
    {
        Assert.Equal("La poesia è di Giuanne Esempiu e dei suoi eredi fino al 2068.", CultureRights.Describe("Giuanne Esempiu", 1998, 2026));
        Assert.Equal("La poesia è libera da diritti: l'autore è morto nel 1950, più di 70 anni fa.", CultureRights.Describe("Giuanne Esempiu", 1950, 2026));
        Assert.Contains("ancora protetta", CultureRights.Describe("Giuanne Esempiu", null, 2026));
        Assert.Equal(2068, CultureRights.ProtectedUntil(1998));
        Assert.Null(CultureRights.ProtectedUntil(null));
    }

    [Theory]
    [InlineData("autore", null, "l'autore")]
    [InlineData("erede", null, "erede")]
    [InlineData("erede", "nipote", "erede, nipote")]
    [InlineData("permesso", null, "con il permesso degli eredi")]
    [InlineData("altro", null, null)]
    [InlineData(null, null, null)]
    public void Come_si_presenta_chi_ha_inserito(string? relation, string? word, string? expected) => Assert.Equal(expected, CultureRights.RelationText(relation, word));
}
