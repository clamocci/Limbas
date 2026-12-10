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

    public static readonly string[] All = [Rhyme, Song, Lullaby, Riddles, Curiosity];
    /// <summary>I tipi fra cui il server sceglie «in evidenza».</summary>
    public static readonly string[] Featurable = [Rhyme, Song, Lullaby];

    /// <summary>Le licenze ammesse nel file: la fonte e la licenza di ogni elemento sono dichiarate.</summary>
    public const string PublicDomain = "pubblico dominio";
    public const string CcBySa = "CC BY-SA 4.0";
    public const string WrittenPermission = "permesso scritto";
    public static readonly string[] Licences = [PublicDomain, CcBySa, WrittenPermission];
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
