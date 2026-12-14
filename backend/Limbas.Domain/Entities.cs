// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Limbas.Domain;

/// <summary>`Removed` = «tolta»: era approvata ed è stata levata dall'archivio con un motivo (non è un rifiuto).</summary>
public enum ProposalStatus { Pending, Approved, Rejected, Withdrawn, Superseded, Removed }
public enum ProposalOrigin { User, Import }

public class Language
{
    /// <summary>Chiave interna. Per le prime quattro coincide col codice ISO (sdc, src, sro, sdn); le altre non ne hanno uno proprio.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Codice ISO 639-3, per i dati aperti; null se la lingua non ne ha uno suo.</summary>
    public string? Iso6393 { get; set; }
    /// <summary>Aperta alle proposte nei progetti delle app (Macondo). Nell'archivio sono aperte tutte.</summary>
    public bool OpenForProposals { get; set; }
    /// <summary>Esiste solo nell'archivio: nei progetti delle app non compare.</summary>
    public bool ArchiveOnly { get; set; }
    public string? OrthographyRules { get; set; }

    /// <summary>La lingua compare nel catalogo e nell'avanzamento del progetto?</summary>
    public bool ListedIn(Project project) => project.AllLanguages || !ArchiveOnly;

    /// <summary>Il progetto accetta proposte in questa lingua (anche senza un curatore)?</summary>
    public bool OpenIn(Project project) => project.AllLanguages || (!ArchiveOnly && OpenForProposals);
}

public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    /// <summary>Generata dal database: minuscole, senza spazi ai lati. Garantisce un solo account per email.</summary>
    public string? NormalizedEmail { get; private set; }
    public string? Nickname { get; set; }
    public bool ShowName { get; set; }
    /// <summary>L'immagine di profilo, facoltativa: la chiave del file sul volume `avatars` (32 cifre esadecimali, nuova a ogni immagine). Mai un percorso.</summary>
    public string? AvatarFile { get; set; }
    public bool IsAdmin { get; set; }
    public bool IsSuspended { get; set; }
    /// <summary>Da quando è sospeso; null se non lo è, o se lo era prima del registro dello staff.</summary>
    public DateTimeOffset? SuspendedAt { get; set; }
    public string? ConsentVersion { get; set; }
    public DateTimeOffset? ConsentAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Quando ha usato un link per la prima volta. Chi non conferma entro 24 ore viene cancellato.</summary>
    public DateTimeOffset? EmailConfirmedAt { get; set; }
    /// <summary>Per entrare con username e password: minuscole, 3–30 caratteri `[a-z0-9._-]`, unico, scelto una volta sola. Non è il soprannome (quello si vede in pubblico).</summary>
    public string? Username { get; set; }
    /// <summary>`pbkdf2-sha256$iterazioni$sale$hash`; null se l'account non ha (ancora) una password. Mai in una risposta, in un registro o nell'audit.</summary>
    public string? PasswordHash { get; set; }
    public DateTimeOffset? PasswordChangedAt { get; set; }
    /// <summary>Password sbagliate nella finestra che comincia a <see cref="FailedLoginWindowStart"/>.</summary>
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? FailedLoginWindowStart { get; set; }
    /// <summary>Fino a quando l'accesso con password è fermo (non cancella niente, scade da sola).</summary>
    public DateTimeOffset? LockedUntil { get; set; }
}

/// <summary>A cosa serve un link mandato per email. Un link vale solo per il suo scopo: nessuno apre una sessione per conto suo.</summary>
public static class TokenPurposes
{
    public const string ConfirmEmail = "confirm-email";
    public const string ResetPassword = "reset-password";
    /// <summary>Non è un link: la riga registra solo che si è mandato l'avviso «hai già un account», per il limite orario. Nasce già usata.</summary>
    public const string Notice = "notice";
    /// <summary>I link dell'accesso senza password, ormai tolti: le righe vecchie restano con questo scopo e non aprono più niente.</summary>
    public const string Legacy = "login";
}

/// <summary>Un accesso esterno (Macondo) collegato a un utente: (Provider, Subject) è unico.</summary>
public class ExternalLogin
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Provider { get; set; } = "";      // macondo
    public string Subject { get; set; } = "";       // il `sub` dell'id_token
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Un accesso esterno cominciato e non ancora concluso. Sul database restano solo gli hash di state e cookie; si usa una volta sola.</summary>
public class ExternalLoginState
{
    public Guid Id { get; set; }
    public string StateHash { get; set; } = "";
    public string BindingHash { get; set; } = "";   // hash del cookie che lega il flusso a questo browser
    public string Provider { get; set; } = "";
    public string Nonce { get; set; } = "";
    public string? Verifier { get; set; }           // PKCE
    public string Next { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

public class Curator
{
    public Guid UserId { get; set; }
    public string LanguageCode { get; set; } = "";
    /// <summary>Da quando è curatore e chi l'ha invitato; null per le nomine fatte prima del registro dello staff.</summary>
    public DateTimeOffset? CreatedAt { get; set; }
    public Guid? InvitedById { get; set; }
    /// <summary>Quale testo delle regole del curatore ha accettato; null per chi è stato nominato prima degli inviti.</summary>
    public string? RulesVersion { get; set; }
}

/// <summary>Invito a curare una lingua, mandato a un'email. Finché non è accettato non dà nessun permesso.</summary>
public class CuratorInvitation
{
    public Guid Id { get; set; }
    /// <summary>Normalizzata; diventa anonima se la persona cancella l'account.</summary>
    public string Email { get; set; } = "";
    public string LanguageCode { get; set; } = "";
    public Guid InvitedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public Guid? AcceptedById { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
}

/// <summary>Le azioni dello staff che finiscono nel registro.</summary>
public static class StaffActionKinds
{
    public const string UserSuspended = "user_suspended";
    public const string UserReinstated = "user_reinstated";
    public const string CuratorAdded = "curator_added";
    public const string CuratorRemoved = "curator_removed";
    public const string CuratorLeft = "curator_left";
    public const string AdminLeft = "admin_left";
    public const string CuratorInvited = "curator_invited";
    public const string InvitationWithdrawn = "invitation_withdrawn";
    public const string InvitationAccepted = "invitation_accepted";
    public const string SelfDecision = "self_decision";
    public const string FormCorrected = "form_corrected";
    public const string MeaningMoved = "meaning_moved";
    public const string VoiceListened = "voice_listened";
    public const string VoiceRemoved = "voice_removed";
    public const string FormRemoved = "form_removed";
    public const string ReportsClosed = "reports_closed";
    public const string PhraseAdded = "phrase_added";
    public const string PhraseRemoved = "phrase_removed";
    public const string WordRemoved = "word_removed";
    public const string PermissionAdded = "permission_added";
    public const string PermissionRemoved = "permission_removed";
    public const string CourseFormChosen = "course_form_chosen";
    public const string CultureApproved = "culture_approved";
    public const string CultureRejected = "culture_rejected";
    public const string CultureRemoved = "culture_removed";
    public const string CultureReportsClosed = "culture_reports_closed";
    public const string CultureCorrected = "culture_corrected";
}

/// <summary>
/// Registro delle azioni dello staff: solo aggiunte. Il database rifiuta le modifiche, e cancella solo le righe più vecchie di 24 mesi.
/// Delle persone si tiene l'id, mai il nome o l'email: chi cancella l'account resta anonimo anche qui.
/// </summary>
public class StaffAction
{
    public Guid Id { get; set; }
    public Guid ActorId { get; set; }
    public string Kind { get; set; } = "";
    public Guid? TargetUserId { get; set; }
    public string? LanguageCode { get; set; }
    public Guid? ProposalId { get; set; }
    /// <summary>La voce di cui si parla (primo ascolto, rimozione).</summary>
    public Guid? RecordingId { get; set; }
    /// <summary>L'invito di cui si parla: l'email si legge da lì, nel registro non si scrive mai.</summary>
    public Guid? InvitationId { get; set; }
    /// <summary>Un dettaglio senza dati personali (la forma, la parola).</summary>
    public string? Detail { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>Un motivo di rifiuto pronto, scritto dai curatori di una lingua. Senza righe valgono quelli di partenza.</summary>
public class RejectionReason
{
    public Guid Id { get; set; }
    public string LanguageCode { get; set; } = "";
    /// <summary>La scritta sul bottone.</summary>
    public string Label { get; set; } = "";
    /// <summary>Il testo che legge chi ha proposto.</summary>
    public string Text { get; set; } = "";
    public int Position { get; set; }
}

public class LoginToken
{
    public Guid Id { get; set; }
    public string TokenHash { get; set; } = "";
    public Guid UserId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    /// <summary>Vedi <see cref="TokenPurposes"/>.</summary>
    public string Purpose { get; set; } = TokenPurposes.Legacy;
}

public class Project
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string? UploadTokenHash { get; set; }
    public string? SourceRevision { get; set; }
    /// <summary>Più forme valide per la stessa frase (parole con le loro varianti): più approvate insieme, forma uguale all'italiano ammessa, «dove si dice».</summary>
    public bool AllowsVariants { get; set; }
    /// <summary>Tutte le lingue sono elencate e aperte alle proposte (l'archivio).</summary>
    public bool AllLanguages { get; set; }
}

public class Unit
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string Text { get; set; } = "";
    /// <summary>sha256 del testo, generato dal database: l'unicità non passa dal testo, che può essere lungo.</summary>
    public string? TextHash { get; private set; }
    public string Context { get; set; } = "";       // vuoto, mai null
    public string? Section { get; set; }
    public string? Note { get; set; }
    /// <summary>Dove compare nell'app, in parole semplici («una conversazione, in basso a destra»); mai una chiave.</summary>
    public string? Screen { get; set; }
    /// <summary>Quante lettere ci stanno più o meno: solo un'indicazione per chi traduce, mai un tetto. Nullo = nessun limite noto.</summary>
    public int? MaxLength { get; set; }
    public int Priority { get; set; }
    /// <summary>Fa parte del nucleo da tradurre (le prime 3000 parole dell'archivio): solo queste contano in «N di 3000» e nelle barre per categoria, e /next le propone per prime.</summary>
    public bool Core { get; set; }
    /// <summary>
    /// Aggiunta da una persona («Aggiungi una parola»), non dall'elenco: nasce spenta e il database la accende solo mentre ha una forma approvata
    /// (trigger `trg_proposals_sync_added_unit`). I caricamenti dell'elenco e del corso non la toccano mai, e «Traduci le parole» non la propone.
    /// </summary>
    public bool AddedByPeople { get; set; }
    public bool Active { get; set; } = true;
    public List<UnitKey> Keys { get; set; } = [];
}

public class UnitKey
{
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public Guid ProjectId { get; set; }
    public string App { get; set; } = "";
    public string Key { get; set; } = "";
}

public class Proposal
{
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public string LanguageCode { get; set; } = "";
    public string Text { get; set; } = "";
    public Guid? AuthorId { get; set; }
    public ProposalOrigin Origin { get; set; }
    public ProposalStatus Status { get; set; } = ProposalStatus.Pending;
    public string? RejectionReason { get; set; }
    public Guid? CuratorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? OriginalProposalId { get; set; }
    /// <summary>Dopo l'approvazione l'autore può togliere il proprio nome, non la frase.</summary>
    public bool AuthorNameHidden { get; set; }
    /// <summary>Dove si dice così (paese, zona), facoltativo; solo nei progetti con varianti.</summary>
    public string? Place { get; set; }
    /// <summary>Decisa alla creazione dal progetto: una proposta di variante può convivere con altre approvate.</summary>
    public bool IsVariant { get; set; }
    /// <summary>Per le forme importate: la fonte scritta (con la pagina o la voce).</summary>
    public string? Source { get; set; }
    /// <summary>L'indirizzo della voce originale; con più fonti, uno per fonte nello stesso ordine.</summary>
    public string? SourceUrl { get; set; }
    /// <summary>La licenza della fonte (<see cref="FormLicenses"/>); null per ciò che scrivono le persone.</summary>
    public string? License { get; set; }
}

public static class FormLicenses
{
    /// <summary>Wikimedia: si può pubblicare, con l'attribuzione.</summary>
    public const string CcBySa = "CC BY-SA 4.0";
    /// <summary>Volume di proprietà riservata: non si pubblica senza permesso scritto.</summary>
    public const string Reserved = "riservata";
    /// <summary>
    /// Il Wikizionario italiano dichiara CC BY-SA, ma molte voci sarde copiano il dizionario protetto di Rubattu
    /// (docs/Da fare/2026-12-07-fonti-parole/verifica-licenze.md): non si carica e non si pubblica.
    /// </summary>
    public const string UnauthorizedHost = "it.wiktionary.org";
}

public enum RecordingStatus { Pending, Approved, Rejected, Withdrawn, Removed }

/// <summary>
/// La voce di una forma. Nasce sempre insieme a una proposta scritta, e testo e voce si decidono separatamente.
/// Di chi parla non si tiene niente: solo se è chi ha mandato la voce o un'altra persona, e il consenso dichiarato.
/// La riga resta anche quando il file è stato cancellato (`FileName` null).
/// </summary>
public class Recording
{
    public Guid Id { get; set; }
    /// <summary>La forma a cui appartiene oggi.</summary>
    public Guid ProposalId { get; set; }
    /// <summary>La proposta con cui è arrivata (serve per «annulla» e per i contributi di chi l'ha mandata).</summary>
    public Guid SubmittedProposalId { get; set; }
    public Guid? AuthorId { get; set; }
    public RecordingStatus Status { get; set; } = RecordingStatus.Pending;
    public string Place { get; set; } = "";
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

/// <summary>I motivi di una segnalazione: elenco chiuso.</summary>
public static class ReportReasons
{
    public const string Spelling = "spelling";
    public const string Place = "place";
    public const string UnwantedVoice = "unwanted_voice";
    public const string Offensive = "offensive";
    public const string Other = "other";
    public static readonly string[] All = [Spelling, Place, UnwantedVoice, Offensive, Other];
}

/// <summary>«Segnala» su una forma approvata o su una sua voce. Chi segnala non si mostra a nessuno.</summary>
public class Report
{
    public Guid Id { get; set; }
    public Guid ProposalId { get; set; }
    public Guid? RecordingId { get; set; }
    public Guid ReporterId { get; set; }
    public string Reason { get; set; } = "";
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedById { get; set; }
    /// <summary>`kept` (lasciata com'è) o `removed`.</summary>
    public string? Outcome { get; set; }
}

/// <summary>Storia delle decisioni: ogni cambio di stato resta, con chi e quando.</summary>
public class ProposalEvent
{
    public Guid Id { get; set; }
    public Guid ProposalId { get; set; }
    public ProposalStatus? FromStatus { get; set; }
    public ProposalStatus ToStatus { get; set; }
    public Guid? ActorId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset At { get; set; }
}

public class Support
{
    public Guid ProposalId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Quando ha detto «d'accordo»: ordina il passaggio della proposta a chi sostiene e la storia. Nullo per le righe di prima.</summary>
    public DateTimeOffset? CreatedAt { get; set; }
    /// <summary>La voce mandata insieme al sostegno (una `Recording` normale della proposta sostenuta).</summary>
    public Guid? RecordingId { get; set; }
}

public class Skip
{
    public Guid Id { get; set; }
    public Guid UnitId { get; set; }
    public string LanguageCode { get; set; } = "";
    public Guid UserId { get; set; }
    /// <summary>L'ultimo salto: le frasi saltate si ripropongono dalla meno recente.</summary>
    public DateTimeOffset SkippedAt { get; set; }
}

public class Session
{
    public Guid Id { get; set; }
    public string TokenHash { get; set; } = "";
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
