// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Domain;

/// <summary>
/// Lo stato di un contributo delle persone. Tutto ciò che viene dai file è `approved`: è l'unico stato che il pubblico vede,
/// insieme a `Active` (le rotte pubbliche li controllano tutti e due: <see cref="CultureStatus.Public"/>).
/// </summary>
public static class CultureStatus
{
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    public const string Withdrawn = "withdrawn";
    /// <summary>Era pubblico e un curatore l'ha tolto (con il motivo).</summary>
    public const string Removed = "removed";

    public static readonly string[] All = [Pending, Approved, Rejected, Withdrawn, Removed];
}

/// <summary>«Tu chi sei per l'autore»: una sola domanda, che vale come dichiarazione dei diritti (tranne `altro`).</summary>
public static class CultureRelations
{
    public const string Author = "autore";
    public const string Heir = "erede";
    public const string Permission = "permesso";
    public const string Other = "altro";

    public static readonly string[] All = [Author, Heir, Permission, Other];
    public const int WordMax = 30;
}

/// <summary>Da dove viene il testo.</summary>
public static class CultureOrigins
{
    public const string Notebook = "quaderno";
    public const string Sheet = "foglio";
    public const string Printed = "stampata";
    public const string Oral = "orale";

    public static readonly string[] All = [Notebook, Sheet, Printed, Oral];
    public const int NoteMax = 200;
}

/// <summary>La fonte convenzionale dei contributi: stesso posto delle fonti dei file, con valori fissi.</summary>
public static class CultureContributions
{
    /// <summary>Il «file» di origine di un contributo: non coincide con nessun nome di file `.json`, quindi il caricamento non lo spegne mai.</summary>
    public const string SourceFile = "contributo";
    public const string SourceAuthor = "Contributo";
    public const string SourceWork = "Inserito dalle persone di Limbas";
    /// <summary>Il testo che la persona accetta: CC BY-SA 4.0 e nome dell'autore con la poesia. Si cambia insieme al testo nel modulo.</summary>
    public const string ConsentVersion = "2026-12-11";
    public const string IdPrefix = "c-";
    public const int MaxPerHour = 20;
    public const int ReportsPerHour = 30;
    public const int ReasonMax = 500;
    public const int NoteMax = 500;
    /// <summary>Le «Note» di chi inserisce (spiegazioni): al massimo questi caratteri, anche su più righe.</summary>
    public const int ExplanationMax = 2000;

    public static bool IsContribution(string sourceFile) => sourceFile == SourceFile;
}

/// <summary>
/// I diritti di una poesia: una funzione sola. L'autore morto da più di 70 anni è libero (anche se l'opera non è mai stata stampata:
/// la legge dà comunque 25 anni a chi la pubblica per primo, ma qui non si chiede); vivo, morto da meno, o con l'anno di morte mancante,
/// serve la dichiarazione di chi inserisce.
/// </summary>
public static class CultureRights
{
    public const int ProtectionYears = 70;

    /// <summary>`annoCorrente − morto > 70`: morto esattamente 70 anni fa non è ancora libero; anno di morte vuoto = non libero.</summary>
    public static bool IsFree(int? diedYear, int currentYear) => diedYear is { } died && currentYear - died > ProtectionYears;

    /// <summary>L'ultimo anno di protezione (morte + 70); null se non si sa quando è morto.</summary>
    public static int? ProtectedUntil(int? diedYear) => diedYear is { } died ? died + ProtectionYears : null;

    /// <summary>
    /// La relazione dichiarata vale per questo autore? `autore`, `erede` e `permesso` sempre (sono la dichiarazione dei diritti);
    /// `altro` solo se l'autore è libero. Una relazione sconosciuta non vale.
    /// </summary>
    public static bool Allows(string? relation, int? diedYear, int currentYear) => relation switch
    {
        CultureRelations.Author or CultureRelations.Heir or CultureRelations.Permission => true,
        CultureRelations.Other => IsFree(diedYear, currentYear),
        _ => false,
    };

    /// <summary>La frase dei diritti, già pronta per la pagina della poesia.</summary>
    public static string Describe(string authorName, int? diedYear, int currentYear)
    {
        if (IsFree(diedYear, currentYear)) return $"La poesia è libera da diritti: l'autore è morto nel {diedYear}, più di {ProtectionYears} anni fa.";
        if (ProtectedUntil(diedYear) is { } until) return $"La poesia è di {authorName} e dei suoi eredi fino al {until}.";
        return $"La poesia è di {authorName}, ancora protetta dal diritto d'autore, e si pubblica con il suo consenso.";
    }

    /// <summary>La frase per ciò che non ha un autore (filastrocche, canti, ninne nanne, indovinelli).</summary>
    public static string DescribeTradition(string? printedNote) => string.IsNullOrEmpty(printedNote)
        ? "Testo della tradizione, condiviso con licenza CC BY-SA 4.0 da chi lo ha inserito."
        : $"Testo tratto da: {printedNote}. Condiviso con licenza CC BY-SA 4.0 da chi lo ha inserito, che dichiara di poterlo fare.";

    /// <summary>Come si presenta chi ha inserito: «l'autore», «erede, nipote», «con il permesso degli eredi»; null per `altro` e per ciò che non ha una relazione.</summary>
    public static string? RelationText(string? relation, string? word) => relation switch
    {
        CultureRelations.Author => "l'autore",
        CultureRelations.Heir => string.IsNullOrWhiteSpace(word) ? "erede" : $"erede, {word}",
        CultureRelations.Permission => "con il permesso degli eredi",
        _ => null,
    };
}

/// <summary>Una segnalazione di un elemento pubblicato.</summary>
public static class CultureReportReasons
{
    public const string Spelling = "spelling";
    public const string Rights = "rights";
    public const string Offensive = "offensive";
    public const string Other = "other";
    public static readonly string[] All = [Spelling, Rights, Offensive, Other];
}

public class CultureReport
{
    public Guid Id { get; set; }
    public string ItemId { get; set; } = "";
    public Guid ReporterId { get; set; }
    public string Reason { get; set; } = "";
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedById { get; set; }
    /// <summary>`kept` (lasciata com'è) o `removed`.</summary>
    public string? Outcome { get; set; }
}

/// <summary>
/// La registrazione di chi legge una poesia (facoltativa): una sola viva per poesia. Stessi stati e stesse regole delle voci delle parole,
/// ma legata a un contributo di «Cultura». La riga resta anche quando il file è stato cancellato (`FileName` null).
/// Se l'elemento sparisce (`ItemId` null) la pulizia toglie file e riga.
/// </summary>
public class CultureReading
{
    /// <summary>La versione del testo del consenso mostrato nel modulo (web/src/lib/registra.ts, `VERSIONE_CONSENSO_LETTURA`): cambiano insieme.</summary>
    public const string CurrentConsent = "lettura-2026-12-13";
    public const int MaxPerHour = 10;

    public Guid Id { get; set; }
    public string? ItemId { get; set; }
    public Guid? AuthorId { get; set; }
    public RecordingStatus Status { get; set; } = RecordingStatus.Pending;
    /// <summary>Chi legge non è chi ha mandato la registrazione.</summary>
    public bool OtherSpeaker { get; set; }
    public string ConsentVersion { get; set; } = "";
    public DateTimeOffset ConsentAt { get; set; }
    public int DurationMs { get; set; }
    public string? FileName { get; set; }
    /// <summary>Perché è stata rifiutata o tolta: la legge chi l'ha mandata.</summary>
    public string? Reason { get; set; }
    public Guid? DecidedById { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
