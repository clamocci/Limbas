// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Domain;

/// <summary>
/// «Frasi e proverbi»: due progetti accanto all'archivio, con le stesse proposte, voci, revisione e segnalazioni.
/// In <see cref="Sayings"/> ogni modo di dire è un'unità (il testo è il significato) e le sue forme sono «lo stesso, altrove».
/// In <see cref="Daily"/> l'unità è la frase italiana scritta dai curatori, la sezione è la situazione.
/// </summary>
public static class PhraseProjects
{
    public const string Sayings = "proverbi";
    public const string Daily = "frasi";
    public static readonly Guid SayingsId = new("00000000-0000-0000-0000-00000000a003");
    public static readonly Guid DailyId = new("00000000-0000-0000-0000-00000000a004");

    public static bool IsPhrase(string slug) => slug is Sayings or Daily;

    /// <summary>L'unità di un modo di dire ha come contesto il suo id, solo per restare unica: non si mostra mai.</summary>
    public static string Context(string slug, string context) => slug == Sayings ? "" : context;
}

/// <summary>Ciò che un modo di dire ha in più di una parola: cos'è, che cosa vuol dire, da dove viene.</summary>
public class SayingDetail
{
    public const string Proverb = "proverb";
    public const string Idiom = "idiom";
    public const string Heard = "heard";
    public const string Book = "book";
    /// <summary>Si può copiare: autore morto da più di 70 anni o licenza libera.</summary>
    public const string Free = "free";
    /// <summary>Si può copiare: c'è un permesso scritto, che l'amministratore registra una volta per libro.</summary>
    public const string Permission = "permission";

    public Guid ProposalId { get; set; }
    public string Kind { get; set; } = Proverb;
    public string Meaning { get; set; } = "";
    public string? Literal { get; set; }
    /// <summary>«Quando si usa»: non è nel modulo, la può aggiungere il curatore.</summary>
    public string? Usage { get; set; }
    public string Source { get; set; } = Heard;
    public string? BookTitle { get; set; }
    public string? BookAuthor { get; set; }
    public string? BookYear { get; set; }
    public string? BookPage { get; set; }
    public string? Copy { get; set; }

    public SayingDetail For(Guid proposal) => new()
    {
        ProposalId = proposal, Kind = Kind, Meaning = Meaning, Literal = Literal, Usage = Usage, Source = Source,
        BookTitle = BookTitle, BookAuthor = BookAuthor, BookYear = BookYear, BookPage = BookPage, Copy = Copy,
    };
}

/// <summary>Il permesso scritto per copiare da un libro. Lo registra l'amministratore, una volta per libro.</summary>
public class BookPermission
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    /// <summary>Titolo e autore senza accenti, spazi e maiuscole: un permesso solo per libro.</summary>
    public string Key { get; set; } = "";
    /// <summary>Chi ha dato il permesso e dov'è conservata la copia.</summary>
    public string Note { get; set; } = "";
    public Guid RegisteredById { get; set; }
    public DateTimeOffset RegisteredAt { get; set; }
}
