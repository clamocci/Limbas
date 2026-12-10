// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Contracts;

// Contratto con Macondo (piano §6.1): non si cambia senza aggiornare il piano.

public record SourceKey(string App, string Key);

/// <summary>`Screen`: dove compare nell'app, in parole semplici. `MaxLength`: quante lettere ci stanno, solo come indicazione (nullo = nessun limite noto).</summary>
public record SourceUnit(string Text, string? Context, string? Section, string? Note, int Priority, List<SourceKey>? Keys,
    string? Screen = null, int? MaxLength = null);

public record ExistingTranslation(string App, string Key, string Language, string Text);

public record SourceUpload(string SourceRevision, List<SourceUnit>? Units, List<ExistingTranslation>? Existing);

public record SourceResult(int Added, int Reactivated, int Deactivated, int Unchanged, int ExistingImported, int ExistingSkipped);

public record CatalogResponse(
    string Project,
    string Language,
    string Revision,
    string? SourceRevision,
    SortedDictionary<string, SortedDictionary<string, string>> Entries,
    List<string> Contributors,
    // Stessa forma di Entries: per ogni chiave, il testo italiano da cui viene la traduzione approvata (quello di oggi della frase).
    // Serve a chi riscrive le traduzioni nelle app: se l'italiano è cambiato nel frattempo, la traduzione vecchia non si scrive.
    SortedDictionary<string, SortedDictionary<string, string>> Sources);
