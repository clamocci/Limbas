// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Domain;

/// <summary>
/// Una categoria di un progetto (per Macondo: una parte dell'app). `Name` è il valore di `Unit.Section`; il resto serve a mostrarla:
/// nome, a cosa serve, ordine suggerito (`Priority`, più alta = prima) e, finché non ha frasi caricate, quante ne ha nell'app (`ExpectedCount`).
/// </summary>
public class ProjectSection
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? Description { get; set; }
    public int Priority { get; set; }
    /// <summary>Quante chiavi ha nell'app: serve alle categorie «in arrivo», quelle senza frasi caricate.</summary>
    public int? ExpectedCount { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>Le categorie di Macondo di oggi (conteggi veri delle chiavi di it.json di Macondo, per prefisso) e quelle in arrivo.</summary>
public static class MacondoSections
{
    public static readonly Guid ProjectId = new("00000000-0000-0000-0000-00000000a001");

    private static ProjectSection S(int n, string name, string display, string description, int priority, int? expected = null) => new()
    {
        Id = new Guid($"00000000-0000-0000-0000-00000000b{n:D3}"), ProjectId = ProjectId, Name = name, DisplayName = display,
        Description = description, Priority = priority, ExpectedCount = expected, Active = true,
    };

    public static readonly ProjectSection[] Seed =
    [
        // Ciò che vede chiunque apre l'app: già caricato.
        S(1, "Accesso", "Accesso", "La porta d'ingresso: entrare, uscire, la password dimenticata.", 100),
        S(2, "Home", "Home", "La prima pagina: il saluto e cosa c'è di nuovo oggi.", 95),
        S(3, "Menu", "Menu e bottoni", "Le voci del menu e i bottoni di ogni pagina.", 90),
        S(21, "Parole comuni", "Parole comuni", "Le parole che tornano in tutta l'app: Salva, Annulla, Chiudi.", 88),
        S(4, "Chat", "Chat: i messaggi", "Scrivere, mandare e ricevere messaggi con una persona.", 85),
        // I moduli più usati.
        S(5, "Chat: gruppi", "Chat: gruppi", "Creare un gruppo, invitare e gestire le persone.", 80, 214),
        S(6, "Chat: eventi", "Chat: eventi", "Organizzare un evento, rispondere all'invito, i posti e la lista d'attesa.", 78, 707),
        S(7, "Chat: chiamate", "Chat: chiamate", "Le chiamate vocali e video, e lo storico.", 76, 94),
        S(8, "Promemoria", "Promemoria", "Le cose da ricordare, con la data e l'avviso.", 74, 257),
        S(9, "Calendario", "Calendario", "Gli impegni del giorno e del mese.", 72, 328),
        S(10, "Spesa", "Spesa", "La lista della spesa, anche condivisa con chi vive con te.", 68, 285),
        S(11, "Note", "Note", "Appunti e liste.", 66, 120),
        S(12, "Bilancio", "Bilancio", "Spese, entrate e budget.", 64, 441),
        S(13, "Ricette", "Ricette", "Le ricette e gli ingredienti.", 62, 343),
        S(14, "Impostazioni", "Impostazioni", "Profilo, privacy, notifiche e moduli da accendere.", 60, 1323),
        // Gli altri moduli.
        S(15, "Piano alimentare", "Piano alimentare", "Il piano dei pasti e come lo si segue.", 50, 900),
        S(16, "Allenamento", "Allenamento", "Le tabelle, le sedute e i percorsi.", 48, 2947),
        S(17, "Club del libro", "Club del libro", "I libri letti, le recensioni e i club.", 46, 667),
        S(18, "Annunci", "Annunci", "Comprare e vendere vicino a te.", 44, 699),
        S(19, "Ciclo", "Ciclo", "Il diario del ciclo e le previsioni.", 42, 472),
        S(20, "Notifiche", "Notifiche", "Gli avvisi dell'app e le preferenze.", 70, 327),
        // Le pagine di chi lavora con Macondo (4398 chiavi) non si propongono ancora: non compaiono nemmeno fra le «in arrivo».
    ];
}
