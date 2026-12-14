// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Domain;

// Le statistiche di visite e ricerche: solo totali per giorno (giorni di Roma). Nessuna colonna per indirizzi IP, stringhe del browser,
// impronte o persone: se ne serve una, la statistica è sbagliata.

/// <summary>Un conteggio di un giorno: la misura e al massimo due dimensioni prese da elenchi chiusi o da cose che esistono.</summary>
public class MetricDaily
{
    public DateOnly Day { get; set; }
    public string Metric { get; set; } = "";
    public string Dim1 { get; set; } = "";
    public string Dim2 { get; set; } = "";
    public int Count { get; set; }
}

/// <summary>Quanti visitatori diversi in un giorno. `Restarted`: il server è ripartito quel giorno (il numero può essere un po' più alto).</summary>
public class MetricDailyVisitors
{
    public DateOnly Day { get; set; }
    public string Scope { get; set; } = "";
    public int Visitors { get; set; }
    public bool Restarted { get; set; }
}

/// <summary>
/// Un testo cercato in un giorno. `Visitors` sono i visitatori diversi di quel testo nel giorno: un testo si mostra solo sopra la soglia.
/// `Matched`: dove ha trovato (`italiano`, il codice di una lingua, `piu`), vuoto se non ha trovato niente.
/// </summary>
public class SearchDaily
{
    public DateOnly Day { get; set; }
    public string Term { get; set; } = "";
    public bool Found { get; set; }
    public string Matched { get; set; } = "";
    public int Count { get; set; }
    public int HomeCount { get; set; }
    public int Visitors { get; set; }
}
