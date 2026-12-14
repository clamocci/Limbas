// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Domain;

/// <summary>
/// «Cultura»: canti, filastrocche, ninne nanne, indovinelli e curiosità. Ogni elemento parte da una lingua e ha sempre una fonte.
/// In C1 i contenuti vengono solo da `data/cultura/*.json` (`make cultura`): un elemento tolto dal file si spegne, mai si cancella.
/// </summary>
public static class CultureKinds
{
    public const string Rhyme = "filastrocca";
    public const string Song = "canto";
    public const string Lullaby = "ninna-nanna";
    public const string Riddles = "indovinelli";
    public const string Curiosity = "curiosita";
    public const string Poem = "poesia";

    public static readonly string[] All = [Rhyme, Song, Lullaby, Riddles, Curiosity, Poem];
    /// <summary>I tipi che si leggono come filastrocche (sezione «filastrocche», con il filtro piccolo).</summary>
    public static readonly string[] RhymeGroup = [Rhyme, Song, Lullaby];
    /// <summary>I tipi che hanno un testo a versi e quindi possono avere argomenti.</summary>
    public static readonly string[] WithTopics = [Rhyme, Song, Lullaby, Poem];
    /// <summary>I tipi fra cui il server sceglie «in evidenza».</summary>
    public static readonly string[] Featurable = [Rhyme, Song, Lullaby];

    /// <summary>Le licenze ammesse nel file: la fonte e la licenza di ogni elemento sono dichiarate.</summary>
    public const string PublicDomain = "pubblico dominio";
    public const string CcBySa = "CC BY-SA 4.0";
    public const string WrittenPermission = "permesso scritto";
    public static readonly string[] Licences = [PublicDomain, CcBySa, WrittenPermission];
}

/// <summary>Le quattro sezioni del sito: ognuna raggruppa uno o più tipi.</summary>
public static class CultureSections
{
    public const string Rhymes = "filastrocche";
    public const string Riddles = "indovinelli";
    public const string Poems = "poesie";
    public const string Curiosities = "curiosita";

    public static readonly string[] All = [Rhymes, Riddles, Poems, Curiosities];

    /// <summary>I tipi di una sezione; null se la sezione non esiste.</summary>
    public static string[]? KindsOf(string? section) => section switch
    {
        Rhymes => CultureKinds.RhymeGroup,
        Riddles => [CultureKinds.Riddles],
        Poems => [CultureKinds.Poem],
        Curiosities => [CultureKinds.Curiosity],
        _ => null,
    };
}

/// <summary>Gli argomenti di una poesia, di una filastrocca, di un canto o di una ninna nanna: elenco chiuso, al massimo <see cref="MaxPerItem"/> per elemento.</summary>
public static class CultureTopics
{
    public const int MaxPerItem = 3;

    public static readonly IReadOnlyList<(string Key, string Label)> All =
    [
        ("natura", "Natura"),
        ("casa-famiglia", "Casa e famiglia"),
        ("lavoro-campagna", "Lavoro e campagna"),
        ("nostalgia", "Nostalgia"),
        ("amore", "Amore"),
        ("fede-feste", "Fede e feste"),
    ];

    public static bool Exists(string? key) => All.Any(t => t.Key == key);
    public static string Label(string key) => All.First(t => t.Key == key).Label;
    public static int Order(string key) { for (var i = 0; i < All.Count; i++) if (All[i].Key == key) return i; return int.MaxValue; }
}

/// <summary>Il ruolo di una riga di un elemento. Le righe sono sempre in coppia: testo e traduzione (o, per gli indovinelli, domanda e risposta).</summary>
public static class CultureLineRoles
{
    /// <summary>I versi: testo nella lingua e traduzione.</summary>
    public const string Verse = "verse";
    /// <summary>I versi «se non aprivano» (alternativa), come i versi.</summary>
    public const string Alternative = "alt";
    /// <summary>Le parole da ricordare: parola e che cosa vuol dire.</summary>
    public const string Word = "word";
    /// <summary>Una figura di una curiosità: nome e descrizione.</summary>
    public const string Figure = "figure";
    /// <summary>Un indovinello: `Text` e `Translation` sono la domanda, `Answer` e `AnswerTranslation` la risposta.</summary>
    public const string Riddle = "riddle";

    public static readonly string[] All = [Verse, Alternative, Word, Figure, Riddle];
}

public class CultureItem
{
    /// <summary>L'id scritto nel file («su-candelarju»): sta anche nell'indirizzo della pagina.</summary>
    public string Id { get; set; } = "";
    public string Kind { get; set; } = CultureKinds.Rhyme;
    public string Title { get; set; } = "";
    public string LanguageCode { get; set; } = "";
    public string? Place { get; set; }
    /// <summary>Il periodo dell'anno, «MM-DD»: anche a cavallo d'anno (dal 12-15 al 01-06). Tutti e due o nessuno.</summary>
    public string? PeriodFrom { get; set; }
    public string? PeriodTo { get; set; }
    /// <summary>«31 dicembre»: quando si diceva, in parole.</summary>
    public string? When { get; set; }
    public string? Intro { get; set; }
    public string? Preview { get; set; }
    public string? Note { get; set; }
    /// <summary>Obbligatorio per le poesie, vuoto per gli altri tipi (CHECK nel database).</summary>
    public Guid? AuthorId { get; set; }
    /// <summary>
    /// Il testo da cercare, già senza maiuscole né accenti (<see cref="CultureKeys.Search"/>): titolo, versi e traduzioni.
    /// Lo scrive solo chi inserisce l'elemento; la ricerca lo cerca con una semplice sottostringa, mai con un'espressione dell'utente.
    /// </summary>
    public string SearchText { get; set; } = "";
    /// <summary>`pending`, `approved`, `rejected`, `withdrawn`, `removed` (<see cref="CultureStatus"/>). Ciò che viene dai file è sempre `approved`.</summary>
    public string Status { get; set; } = CultureStatus.Approved;
    /// <summary>Chi l'ha inserito (solo per i contributi); resta vuoto per i file e dopo la cancellazione dell'account.</summary>
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    /// <summary>Il curatore che ha approvato, rifiutato o tolto; per un ritiro resta vuoto.</summary>
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    /// <summary>Il motivo di un rifiuto o di una rimozione: lo legge chi ha inserito.</summary>
    public string? DecisionNote { get; set; }
    /// <summary>Quando un curatore ha corretto i testi dal sito: da allora il caricamento dei file non li riscrive.</summary>
    public DateTimeOffset? CorrectedAt { get; set; }
    /// <summary>Solo per le poesie dei contributi: «Tu chi sei per l'autore» (<see cref="CultureRelations"/>) e la parola libera facoltativa («nipote»).</summary>
    public string? AuthorRelation { get; set; }
    public string? RelationWord { get; set; }
    public DateTimeOffset? RightsConsentAt { get; set; }
    public string? RightsConsentVersion { get; set; }
    /// <summary>Da dove viene (<see cref="CultureOrigins"/>) e dove: il titolo del libro, per una stampata.</summary>
    public string? OriginKind { get; set; }
    public string? OriginNote { get; set; }
    /// <summary>Se chi inserisce ha permesso di mostrare «chi era» l'autore; passa all'autore quando il contributo lo crea.</summary>
    public bool ShowBio { get; set; } = true;


    // Fonte: sempre presente.
    public string SourceAuthor { get; set; } = "";
    public string SourceWork { get; set; } = "";
    public string? SourcePublisher { get; set; }
    public int SourceYear { get; set; }
    public string SourcePage { get; set; } = "";
    /// <summary>L'indirizzo dell'immagine della pagina originale (si apre in un'altra scheda).</summary>
    public string SourceImageUrl { get; set; } = "";
    public string? SourceCopyUrl { get; set; }
    public string License { get; set; } = CultureKinds.PublicDomain;

    /// <summary>Il file da cui viene (nome, senza cartella): un elemento tolto da quel file si spegne.</summary>
    public string SourceFile { get; set; } = "";
    /// <summary>Spento = tolto dal file o non più verificato: non esce da nessuna rotta pubblica.</summary>
    public bool Active { get; set; } = true;
    public DateTimeOffset LoadedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public class CultureLine
{
    public string ItemId { get; set; } = "";
    public string Role { get; set; } = CultureLineRoles.Verse;
    public int Position { get; set; }
    public string Text { get; set; } = "";
    public string Translation { get; set; } = "";
    public string? Answer { get; set; }
    public string? AnswerTranslation { get; set; }
}

/// <summary>
/// Chi ha scritto una poesia. L'autore è identificato da nome, paese e anno di nascita insieme (senza maiuscole né accenti: <see cref="CultureKeys"/>);
/// se uno dei tre cambia è un altro autore. Mai cancellato; esce solo se ha almeno una poesia visibile.
/// </summary>
public class CultureAuthor
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Place { get; set; } = "";
    public int BornYear { get; set; }
    public bool BornApprox { get; set; }
    public int? DiedYear { get; set; }
    public string? Bio { get; set; }
    /// <summary>Chi lo racconta («Anna, sua nipote»).</summary>
    public string? BioBy { get; set; }
    /// <summary>Il permesso di mostrare «chi era»: vero per gli autori dei file, scelto da chi inserisce quando verrà S2.</summary>
    public bool ShowBio { get; set; } = true;
    /// <summary>Le chiavi dell'indice unico: calcolate solo da <see cref="CultureKeys.Name"/> e <see cref="CultureKeys.Place"/>.</summary>
    public string NameKey { get; set; } = "";
    public string PlaceKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Un argomento di un elemento (al massimo tre).</summary>
public class CultureItemTopic
{
    public string ItemId { get; set; } = "";
    public string Topic { get; set; } = "";
}

/// <summary>
/// La scheda di una figura di una curiosità. `Looks`, `Threatens` e `WhenWhere` nulli vogliono dire «la fonte non lo dice»:
/// il server non inventa, il sito scrive la frase fissa.
/// </summary>
public class CultureFigure
{
    public string ItemId { get; set; } = "";
    public int Position { get; set; }
    public string Name { get; set; } = "";
    /// <summary>La riga breve.</summary>
    public string Summary { get; set; } = "";
    public string? Looks { get; set; }
    public string? Threatens { get; set; }
    public string? WhenWhere { get; set; }
    /// <summary>Il passo della fonte, nella grafia originale: testo, pagina e indirizzo dell'immagine, tutti e tre o nessuno.</summary>
    public string? QuoteText { get; set; }
    public string? QuotePage { get; set; }
    public string? QuoteImageUrl { get; set; }
}

/// <summary>Una parola dell'archivio collegata a una figura.</summary>
public class CultureFigureWord
{
    public string ItemId { get; set; } = "";
    public int FigurePosition { get; set; }
    public int Position { get; set; }
    public string Word { get; set; } = "";
    public string LanguageCode { get; set; } = "";
}
