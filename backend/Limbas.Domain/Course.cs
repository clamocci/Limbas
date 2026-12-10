// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Domain;

/// <summary>
/// I corsi di lingua: un progetto accanto all'archivio, con le sue unità. Le unità del progetto «corso» servono solo alle schede
/// che hanno campi (verbi, nomi, aggettivi) e alle frasi: non compaiono in nessuna pagina pubblica né nei conteggi dell'archivio.
/// </summary>
public static class CourseProject
{
    public const string Slug = "corso";
    public static readonly Guid Id = new("00000000-0000-0000-0000-00000000a005");

    public const string Word = "word";
    public const string Noun = "noun";
    public const string Adjective = "adjective";
    public const string Verb = "verb";
    public const string Phrase = "phrase";
    public static readonly string[] Kinds = [Word, Noun, Adjective, Verb, Phrase];

    /// <summary>Per i verbi, la chiave del verbo usato: sta nelle forme della proposta ma non è un campo della scheda.</summary>
    public const string Infinitive = "inf";
    public const string Present = "presente";

    /// <summary>Le chiavi dei campi: elenco chiuso. Per le persone, la persona come si legge nella tabella di una parola.</summary>
    public static readonly IReadOnlyDictionary<string, string?> FieldKeys = new Dictionary<string, string?>
    {
        ["sg"] = null, ["pl"] = null, ["m_sg"] = null, ["f_sg"] = null, ["m_pl"] = null, ["f_pl"] = null, ["m"] = null, ["f"] = null,
        ["1s"] = "io", ["2s"] = "tu", ["3s"] = "lui, lei", ["1p"] = "noi", ["2p"] = "voi", ["3p"] = "loro",
    };

    public static string? Person(string key) => FieldKeys.GetValueOrDefault(key);
}

/// <summary>
/// Una scheda di una lezione. `UnitId` è l'unità che raccoglie le risposte (unica): una unità «corso» per le schede con campi e per le frasi,
/// l'unità dell'archivio per una parola che non cambia (allora `WordUnitId` è la stessa). `WordUnitId` è la parola dell'archivio a cui
/// la scheda si aggancia; vuota per le frasi.
/// </summary>
public class CourseCard
{
    public Guid Id { get; set; }
    public int Lesson { get; set; }
    public int Position { get; set; }
    public string Theme { get; set; } = "";
    public string Kind { get; set; } = CourseProject.Word;
    /// <summary>Solo per i verbi.</summary>
    public string? Tense { get; set; }
    public Guid UnitId { get; set; }
    public Guid? WordUnitId { get; set; }
    /// <summary>Solo per le frasi: quando si dice.</summary>
    public string? Situation { get; set; }
}

public class CourseField
{
    public Guid CardId { get; set; }
    public string Key { get; set; } = "";
    public int Position { get; set; }
    /// <summary>Come lo si chiede, in italiano («io mangio», «i cani»).</summary>
    public string Label { get; set; } = "";
    public string? Hint { get; set; }
    /// <summary>Una frase d'uso con la forma fra asterischi.</summary>
    public string? Example { get; set; }
}

/// <summary>Una forma di una proposta con più forme (una scheda compilata è una sola proposta): la chiave del campo e ciò che si è scritto.</summary>
public class ProposalForm
{
    public Guid ProposalId { get; set; }
    public string Key { get; set; } = "";
    public string Text { get; set; } = "";

    public ProposalForm For(Guid proposal) => new() { ProposalId = proposal, Key = Key, Text = Text };
}

/// <summary>
/// La «forma del corso» di una unità in una lingua, scelta da un curatore. Vale solo su una proposta approvata di quella unità e lingua:
/// segue la proposta se viene corretta e sparisce quando non è più approvata (vedi `CourseChoices`).
/// </summary>
public class CourseChoice
{
    public Guid UnitId { get; set; }
    public string LanguageCode { get; set; } = "";
    public Guid ProposalId { get; set; }
    public Guid ChosenById { get; set; }
    public DateTimeOffset ChosenAt { get; set; }
}
