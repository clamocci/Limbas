// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Persistence;

public class LimbasDb(DbContextOptions<LimbasDb> options) : DbContext(options)
{
    public const string Schema = "limbas";
    public const int LanguageCodeLength = 20;

    public DbSet<Language> Languages => Set<Language>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Curator> Curators => Set<Curator>();
    public DbSet<LoginToken> LoginTokens => Set<LoginToken>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();
    public DbSet<ExternalLoginState> ExternalLoginStates => Set<ExternalLoginState>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<ProjectSection> ProjectSections => Set<ProjectSection>();
    public DbSet<UnitKey> UnitKeys => Set<UnitKey>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<ProposalEvent> ProposalEvents => Set<ProposalEvent>();
    public DbSet<Support> Supports => Set<Support>();
    public DbSet<Skip> Skips => Set<Skip>();
    public DbSet<StaffAction> StaffActions => Set<StaffAction>();
    public DbSet<CuratorInvitation> CuratorInvitations => Set<CuratorInvitation>();
    public DbSet<RejectionReason> RejectionReasons => Set<RejectionReason>();
    public DbSet<Recording> Recordings => Set<Recording>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<SayingDetail> Sayings => Set<SayingDetail>();
    public DbSet<WordDetail> WordDetails => Set<WordDetail>();
    public DbSet<BookPermission> BookPermissions => Set<BookPermission>();
    public DbSet<CourseCard> CourseCards => Set<CourseCard>();
    public DbSet<CourseField> CourseFields => Set<CourseField>();
    public DbSet<ProposalForm> ProposalForms => Set<ProposalForm>();
    public DbSet<CultureItem> CultureItems => Set<CultureItem>();
    public DbSet<CultureLine> CultureLines => Set<CultureLine>();
    public DbSet<CultureAuthor> CultureAuthors => Set<CultureAuthor>();
    public DbSet<CultureReport> CultureReports => Set<CultureReport>();
    public DbSet<CultureReading> CultureReadings => Set<CultureReading>();
    public DbSet<CultureItemTopic> CultureItemTopics => Set<CultureItemTopic>();
    public DbSet<CultureFigure> CultureFigures => Set<CultureFigure>();
    public DbSet<CultureFigureWord> CultureFigureWords => Set<CultureFigureWord>();
    public DbSet<CourseChoice> CourseChoices => Set<CourseChoice>();
    public DbSet<MetricDaily> MetricDaily => Set<MetricDaily>();
    public DbSet<MetricDailyVisitors> MetricDailyVisitors => Set<MetricDailyVisitors>();
    public DbSet<SearchDaily> SearchDaily => Set<SearchDaily>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);

        b.Entity<Language>(e =>
        {
            e.ToTable("languages");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(LanguageCodeLength);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Iso6393).HasMaxLength(3);
            e.HasData(
                new Language { Code = "sdc", Name = "Sassarese", Iso6393 = "sdc", OpenForProposals = true },
                new Language { Code = "src", Name = "Sardo logudorese", Iso6393 = "src" },
                new Language { Code = "sro", Name = "Sardo campidanese", Iso6393 = "sro" },
                new Language { Code = "sdn", Name = "Gallurese", Iso6393 = "sdn" },
                new Language { Code = "algherese", Name = "Algherese", ArchiveOnly = true },
                new Language { Code = "tabarchino", Name = "Tabarchino", ArchiveOnly = true },
                new Language { Code = "nuorese", Name = "Sardo nuorese", ArchiveOnly = true });
        });

        b.Entity<User>(e =>
        {
            e.Property(x => x.NormalizedEmail)
                .HasComputedColumnSql("lower(btrim(\"Email\"))", stored: true);
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Nickname).HasMaxLength(60);
            e.Property(x => x.AvatarFile).HasMaxLength(32);
            e.HasIndex(x => x.AvatarFile).IsUnique().HasFilter("\"AvatarFile\" IS NOT NULL");
            e.Property(x => x.Username).HasMaxLength(30);
            e.HasIndex(x => x.Username).IsUnique().HasFilter("\"Username\" IS NOT NULL");
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.ToTable("users", t => t.HasCheckConstraint("ck_users_username_format", "\"Username\" IS NULL OR \"Username\" ~ '^[a-z0-9._-]{3,30}$'"));
        });

        b.Entity<Curator>(e =>
        {
            e.ToTable("curators");
            e.HasKey(x => new { x.UserId, x.LanguageCode });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode);
        });

        // Nessuna chiave esterna: il registro resta anche se ciò che nomina cambia. Il divieto di modifica (e di cancellazione delle righe recenti) è un trigger (migration).
        b.Entity<StaffAction>(e =>
        {
            e.ToTable("staff_actions");
            e.Property(x => x.Kind).HasMaxLength(40);
            e.Property(x => x.LanguageCode).HasMaxLength(LanguageCodeLength);
            e.Property(x => x.Detail).HasMaxLength(300);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasIndex(x => x.At);
            // «Le decisioni di una persona nel periodo» (numeri dei revisori).
            e.HasIndex(x => new { x.ActorId, x.At });
        });

        b.Entity<CuratorInvitation>(e =>
        {
            e.ToTable("curator_invitations");
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.LanguageCode).HasMaxLength(LanguageCodeLength);
            // Un solo invito aperto per persona e lingua.
            e.HasIndex(x => new { x.Email, x.LanguageCode }).IsUnique().HasFilter("\"AcceptedAt\" IS NULL AND \"WithdrawnAt\" IS NULL");
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RejectionReason>(e =>
        {
            e.ToTable("rejection_reasons");
            e.Property(x => x.LanguageCode).HasMaxLength(LanguageCodeLength);
            e.Property(x => x.Label).HasMaxLength(40);
            e.Property(x => x.Text).HasMaxLength(500);
            e.HasIndex(x => new { x.LanguageCode, x.Position });
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<LoginToken>(e =>
        {
            e.ToTable("login_tokens");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.Purpose).HasMaxLength(20).HasDefaultValue(TokenPurposes.Legacy);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<Session>(e =>
        {
            e.ToTable("sessions");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ExternalLogin>(e =>
        {
            e.ToTable("external_logins", t => t.HasCheckConstraint("ck_external_logins_provider", "\"Provider\" IN ('google','apple','macondo')"));
            e.Property(x => x.Provider).HasMaxLength(20);
            e.Property(x => x.Subject).HasMaxLength(255);
            e.HasIndex(x => new { x.Provider, x.Subject }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ExternalLoginState>(e =>
        {
            e.ToTable("external_login_states");
            e.Property(x => x.Provider).HasMaxLength(20);
            e.Property(x => x.Next).HasMaxLength(512);
            e.HasIndex(x => x.StateHash).IsUnique();
            e.HasIndex(x => x.ExpiresAt);
        });

        b.Entity<Project>(e =>
        {
            e.ToTable("projects");
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasData(
                new Project { Id = new Guid("00000000-0000-0000-0000-00000000a001"), Slug = "macondo", Name = "Macondo" },
                new Project { Id = new Guid("00000000-0000-0000-0000-00000000a002"), Slug = "archivio", Name = "Archivio delle parole", AllowsVariants = true, AllLanguages = true },
                new Project { Id = PhraseProjects.SayingsId, Slug = PhraseProjects.Sayings, Name = "Modi di dire e proverbi", AllowsVariants = true, AllLanguages = true },
                new Project { Id = PhraseProjects.DailyId, Slug = PhraseProjects.Daily, Name = "Frasi di tutti i giorni", AllowsVariants = true, AllLanguages = true },
                new Project { Id = CourseProject.Id, Slug = CourseProject.Slug, Name = "Corsi di lingua", AllowsVariants = true, AllLanguages = true },
                new Project { Id = WordProjects.LocalId, Slug = WordProjects.Local, Name = "Parole locali", AllowsVariants = true, AllLanguages = true });
        });

        b.Entity<ProjectSection>(e =>
        {
            e.ToTable("project_sections");
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.DisplayName).HasMaxLength(120);
            e.Property(x => x.Description).HasMaxLength(300);
            e.HasIndex(x => new { x.ProjectId, x.Name }).IsUnique();
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasData(MacondoSections.Seed);
        });

        b.Entity<Unit>(e =>
        {
            e.ToTable("units", t =>
            {
                t.HasCheckConstraint("ck_units_max_length", "\"MaxLength\" IS NULL OR (\"MaxLength\" BETWEEN 1 AND 1000)");
                t.HasCheckConstraint("ck_units_screen_length", "\"Screen\" IS NULL OR char_length(\"Screen\") <= 300");
            });
            e.Property(x => x.TextHash)
                .HasComputedColumnSql("limbas.text_hash(\"Text\")", stored: true);
            e.HasIndex(x => new { x.ProjectId, x.TextHash, x.Context }).IsUnique();
            e.Property(x => x.Context).HasDefaultValue("");
            e.HasAlternateKey(x => new { x.Id, x.ProjectId });
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            // La chiave porta lo stesso progetto dell'unità: lo garantisce la chiave esterna composta.
            e.HasMany(x => x.Keys).WithOne().HasForeignKey(k => new { k.UnitId, k.ProjectId })
                .HasPrincipalKey(u => new { u.Id, u.ProjectId }).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<UnitKey>(e =>
        {
            e.ToTable("unit_keys");
            e.HasIndex(x => new { x.ProjectId, x.App, x.Key }).IsUnique();
        });

        b.Entity<Proposal>(e =>
        {
            // Una forma CC BY-SA senza fonte e indirizzo non può esistere: l'attribuzione è parte della licenza.
            e.ToTable("proposals", t => t.HasCheckConstraint("ck_proposals_attribution",
                "\"License\" IS DISTINCT FROM 'CC BY-SA 4.0' OR (\"Source\" IS NOT NULL AND \"SourceUrl\" IS NOT NULL)"));
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Origin).HasConversion<string>().HasMaxLength(20);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CuratorId);
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.OriginalProposalId);
            e.Property(x => x.Place).HasMaxLength(80);
            e.Property(x => x.Source).HasMaxLength(1000);
            e.Property(x => x.SourceUrl).HasMaxLength(1000);
            e.Property(x => x.License).HasMaxLength(20);
            // Al massimo una proposta approvata per unità e lingua, imposto dal database (le varianti, dove più forme valgono insieme, ne restano fuori).
            e.HasIndex(x => new { x.UnitId, x.LanguageCode })
                .IsUnique()
                .HasFilter("\"Status\" = 'Approved' AND NOT \"IsVariant\"")
                .HasDatabaseName("ux_proposals_one_approved");
            e.HasIndex(x => new { x.LanguageCode, x.Status });
        });

        b.Entity<ProposalEvent>(e =>
        {
            e.ToTable("proposal_events");
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.ProposalId);
            e.HasIndex(x => new { x.ActorId, x.At });
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId);
        });

        b.Entity<Support>(e =>
        {
            e.ToTable("supports");
            e.HasKey(x => new { x.ProposalId, x.UserId });
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Recording>().WithMany().HasForeignKey(x => x.RecordingId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.RecordingId).IsUnique().HasFilter("\"RecordingId\" IS NOT NULL");
        });

        b.Entity<Recording>(e =>
        {
            e.ToTable("recordings");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Place).HasMaxLength(80);
            e.Property(x => x.ConsentVersion).HasMaxLength(40);
            e.Property(x => x.FileName).HasMaxLength(80);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasIndex(x => x.ProposalId);
            e.HasIndex(x => x.SubmittedProposalId);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.DecidedById);
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.SubmittedProposalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId);
        });

        b.Entity<Report>(e =>
        {
            e.ToTable("reports");
            e.Property(x => x.Reason).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.Outcome).HasMaxLength(20);
            e.HasIndex(x => x.ProposalId);
            e.HasIndex(x => x.ClosedAt);
            e.HasIndex(x => x.ReporterId);
            // Una segnalazione aperta per persona e bersaglio (la forma intera ha la voce vuota, che qui conta come valore).
            e.HasIndex(x => new { x.ReporterId, x.ProposalId, x.RecordingId }).IsUnique().HasFilter("\"ClosedAt\" IS NULL").AreNullsDistinct(false);
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Recording>().WithMany().HasForeignKey(x => x.RecordingId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReporterId);
        });

        b.Entity<SayingDetail>(e =>
        {
            e.ToTable("saying_details");
            e.HasKey(x => x.ProposalId);
            e.Property(x => x.Kind).HasMaxLength(10);
            e.Property(x => x.Meaning).HasMaxLength(500);
            e.Property(x => x.Literal).HasMaxLength(300);
            e.Property(x => x.Usage).HasMaxLength(500);
            e.Property(x => x.Source).HasMaxLength(10);
            e.Property(x => x.BookTitle).HasMaxLength(200);
            e.Property(x => x.BookAuthor).HasMaxLength(200);
            e.Property(x => x.BookYear).HasMaxLength(20);
            e.Property(x => x.BookPage).HasMaxLength(20);
            e.Property(x => x.Copy).HasMaxLength(12);
            e.HasOne<Proposal>().WithOne().HasForeignKey<SayingDetail>(x => x.ProposalId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WordDetail>(e =>
        {
            e.ToTable("word_details");
            e.HasKey(x => x.ProposalId);
            e.Property(x => x.Meaning).HasMaxLength(WordProjects.MeaningMax);
            e.HasOne<Proposal>().WithOne().HasForeignKey<WordDetail>(x => x.ProposalId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BookPermission>(e =>
        {
            e.ToTable("book_permissions");
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Author).HasMaxLength(200);
            e.Property(x => x.Key).HasMaxLength(420);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => x.Key).IsUnique();
        });

        b.Entity<CourseCard>(e =>
        {
            e.ToTable("course_cards", t => t.HasCheckConstraint("ck_course_cards_kind", "\"Kind\" IN ('word','noun','adjective','verb','phrase')"));
            e.Property(x => x.Theme).HasMaxLength(80);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Tense).HasMaxLength(20);
            e.Property(x => x.Situation).HasMaxLength(300);
            // Una scheda per unità: è così che si riconosce al ricaricamento.
            e.HasIndex(x => x.UnitId).IsUnique();
            e.HasIndex(x => new { x.Lesson, x.Position });
            e.HasIndex(x => x.WordUnitId);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.WordUnitId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CourseField>(e =>
        {
            e.ToTable("course_fields");
            e.HasKey(x => new { x.CardId, x.Key });
            e.Property(x => x.Key).HasMaxLength(10);
            e.Property(x => x.Label).HasMaxLength(120);
            e.Property(x => x.Hint).HasMaxLength(120);
            e.Property(x => x.Example).HasMaxLength(300);
            e.HasOne<CourseCard>().WithMany().HasForeignKey(x => x.CardId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ProposalForm>(e =>
        {
            e.ToTable("proposal_forms");
            e.HasKey(x => new { x.ProposalId, x.Key });
            e.Property(x => x.Key).HasMaxLength(10);
            e.Property(x => x.Text).HasMaxLength(80);
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CourseChoice>(e =>
        {
            e.ToTable("course_choices");
            e.HasKey(x => new { x.UnitId, x.LanguageCode });
            e.Property(x => x.LanguageCode).HasMaxLength(LanguageCodeLength);
            e.HasIndex(x => x.ProposalId);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ChosenById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CultureItem>(e =>
        {
            e.ToTable("culture_items", t =>
            {
                t.HasCheckConstraint("ck_culture_items_kind", "\"Kind\" IN ('filastrocca','canto','ninna-nanna','indovinelli','curiosita','poesia')");
                t.HasCheckConstraint("ck_culture_items_author", "(\"Kind\" = 'poesia') = (\"AuthorId\" IS NOT NULL)");
                t.HasCheckConstraint("ck_culture_items_license", "\"License\" IN ('pubblico dominio','CC BY-SA 4.0','permesso scritto')");
                t.HasCheckConstraint("ck_culture_items_period", "(\"PeriodFrom\" IS NULL) = (\"PeriodTo\" IS NULL)");
                t.HasCheckConstraint("ck_culture_items_status", "\"Status\" IN ('pending','approved','rejected','withdrawn','removed')");
                t.HasCheckConstraint("ck_culture_items_relation", "\"AuthorRelation\" IS NULL OR \"AuthorRelation\" IN ('autore','erede','permesso','altro')");
                t.HasCheckConstraint("ck_culture_items_origin", "\"OriginKind\" IS NULL OR \"OriginKind\" IN ('quaderno','foglio','stampata','orale')");
                // Solo un contributo può non essere approvato, e un contributo non si salva senza il consenso registrato e la licenza dichiarata.
                t.HasCheckConstraint("ck_culture_items_contribution", "(\"SourceFile\" = 'contributo' OR \"Status\" = 'approved') AND (\"SourceFile\" <> 'contributo' OR (\"RightsConsentAt\" IS NOT NULL AND \"RightsConsentVersion\" IS NOT NULL AND \"License\" = 'CC BY-SA 4.0'))");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(80);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.LanguageCode).HasMaxLength(LanguageCodeLength);
            e.Property(x => x.Place).HasMaxLength(120);
            e.Property(x => x.PeriodFrom).HasMaxLength(5);
            e.Property(x => x.PeriodTo).HasMaxLength(5);
            e.Property(x => x.When).HasMaxLength(80);
            e.Property(x => x.Intro).HasMaxLength(4000);
            e.Property(x => x.Preview).HasMaxLength(500);
            e.Property(x => x.Note).HasMaxLength(CultureContributions.ExplanationMax);
            e.Property(x => x.SourceAuthor).HasMaxLength(200);
            e.Property(x => x.SourceWork).HasMaxLength(300);
            e.Property(x => x.SourcePublisher).HasMaxLength(200);
            e.Property(x => x.SourcePage).HasMaxLength(40);
            e.Property(x => x.SourceImageUrl).HasMaxLength(500);
            e.Property(x => x.SourceCopyUrl).HasMaxLength(500);
            e.Property(x => x.License).HasMaxLength(30);
            e.Property(x => x.SourceFile).HasMaxLength(200);
            e.Property(x => x.SearchText).HasDefaultValue("");
            e.Property(x => x.Status).HasMaxLength(10).HasDefaultValue(CultureStatus.Approved);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.AuthorRelation).HasMaxLength(10);
            e.Property(x => x.RelationWord).HasMaxLength(CultureRelations.WordMax);
            e.Property(x => x.RightsConsentVersion).HasMaxLength(20);
            e.Property(x => x.OriginKind).HasMaxLength(10);
            e.Property(x => x.OriginNote).HasMaxLength(CultureOrigins.NoteMax);
            e.Property(x => x.ShowBio).HasDefaultValue(true);
            e.HasIndex(x => new { x.Active, x.Kind });
            e.HasIndex(x => x.AuthorId);
            e.HasIndex(x => new { x.Status, x.LanguageCode });
            e.HasIndex(x => x.SubmittedBy);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SubmittedBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedBy).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CultureAuthor>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CultureReading>(e =>
        {
            e.ToTable("culture_readings");
            e.Property(x => x.ItemId).HasMaxLength(80);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ConsentVersion).HasMaxLength(40);
            e.Property(x => x.FileName).HasMaxLength(80);
            e.Property(x => x.Reason).HasMaxLength(500);
            // Una sola registrazione viva (in attesa o approvata) per poesia.
            e.HasIndex(x => x.ItemId).IsUnique().HasFilter("\"Status\" IN ('Pending','Approved')");
            e.HasIndex(x => x.AuthorId);
            // Un elemento cancellato lascia la riga senza elemento: la pulizia toglie il file.
            e.HasOne<CultureItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId);
        });

        b.Entity<CultureReport>(e =>
        {
            e.ToTable("culture_reports");
            e.HasKey(x => x.Id);
            e.Property(x => x.ItemId).HasMaxLength(80);
            e.Property(x => x.Reason).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(CultureContributions.NoteMax);
            e.Property(x => x.Outcome).HasMaxLength(10);
            // Una segnalazione aperta per persona e elemento: ripetere non ne aggiunge.
            e.HasIndex(x => new { x.ItemId, x.ReporterId }).IsUnique().HasFilter("\"ClosedAt\" IS NULL");
            e.HasIndex(x => x.ReporterId);
            e.HasOne<CultureItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ClosedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CultureAuthor>(e =>
        {
            e.ToTable("culture_authors", t =>
            {
                t.HasCheckConstraint("ck_culture_authors_died", "\"DiedYear\" IS NULL OR \"DiedYear\" >= \"BornYear\"");
                t.HasCheckConstraint("ck_culture_authors_key", "\"NameKey\" <> '' AND \"PlaceKey\" <> ''");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Place).HasMaxLength(120);
            e.Property(x => x.Bio).HasMaxLength(400);
            e.Property(x => x.BioBy).HasMaxLength(120);
            e.Property(x => x.NameKey).HasMaxLength(240);
            e.Property(x => x.PlaceKey).HasMaxLength(240);
            // Nome, paese e anno di nascita insieme: se uno cambia è un altro autore.
            e.HasIndex(x => new { x.NameKey, x.PlaceKey, x.BornYear }).IsUnique();
        });

        b.Entity<CultureItemTopic>(e =>
        {
            e.ToTable("culture_item_topics", t => t.HasCheckConstraint("ck_culture_item_topics_topic",
                "\"Topic\" IN ('natura','casa-famiglia','lavoro-campagna','nostalgia','amore','fede-feste')"));
            e.HasKey(x => new { x.ItemId, x.Topic });
            e.Property(x => x.ItemId).HasMaxLength(80);
            e.Property(x => x.Topic).HasMaxLength(20);
            e.HasIndex(x => x.Topic);
            e.HasOne<CultureItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CultureFigure>(e =>
        {
            e.ToTable("culture_figures", t => t.HasCheckConstraint("ck_culture_figures_quote",
                "(\"QuoteText\" IS NULL) = (\"QuotePage\" IS NULL) AND (\"QuoteText\" IS NULL) = (\"QuoteImageUrl\" IS NULL)"));
            e.HasKey(x => new { x.ItemId, x.Position });
            e.Property(x => x.ItemId).HasMaxLength(80);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Summary).HasMaxLength(500);
            e.Property(x => x.Looks).HasMaxLength(1000);
            e.Property(x => x.Threatens).HasMaxLength(500);
            e.Property(x => x.WhenWhere).HasMaxLength(300);
            e.Property(x => x.QuoteText).HasMaxLength(1500);
            e.Property(x => x.QuotePage).HasMaxLength(40);
            e.Property(x => x.QuoteImageUrl).HasMaxLength(500);
            e.HasOne<CultureItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CultureFigureWord>(e =>
        {
            e.ToTable("culture_figure_words");
            e.HasKey(x => new { x.ItemId, x.FigurePosition, x.Position });
            e.Property(x => x.ItemId).HasMaxLength(80);
            e.Property(x => x.Word).HasMaxLength(60);
            e.Property(x => x.LanguageCode).HasMaxLength(LanguageCodeLength);
            e.HasOne<CultureFigure>().WithMany().HasForeignKey(x => new { x.ItemId, x.FigurePosition }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CultureLine>(e =>
        {
            e.ToTable("culture_lines", t => t.HasCheckConstraint("ck_culture_lines_role", "\"Role\" IN ('verse','alt','word','figure','riddle')"));
            e.HasKey(x => new { x.ItemId, x.Role, x.Position });
            e.Property(x => x.ItemId).HasMaxLength(80);
            e.Property(x => x.Role).HasMaxLength(10);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.Property(x => x.Translation).HasMaxLength(1000);
            e.Property(x => x.Answer).HasMaxLength(500);
            e.Property(x => x.AnswerTranslation).HasMaxLength(500);
            e.HasOne<CultureItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MetricDaily>(e =>
        {
            e.ToTable("metric_daily");
            e.HasKey(x => new { x.Day, x.Metric, x.Dim1, x.Dim2 });
            e.Property(x => x.Metric).HasMaxLength(40);
            e.Property(x => x.Dim1).HasMaxLength(80);
            e.Property(x => x.Dim2).HasMaxLength(80);
        });

        b.Entity<MetricDailyVisitors>(e =>
        {
            e.ToTable("metric_daily_visitors");
            e.HasKey(x => new { x.Day, x.Scope });
            e.Property(x => x.Scope).HasMaxLength(40);
        });

        b.Entity<SearchDaily>(e =>
        {
            e.ToTable("search_daily");
            e.HasKey(x => new { x.Day, x.Term, x.Found, x.Matched });
            e.Property(x => x.Term).HasMaxLength(60);
            e.Property(x => x.Matched).HasMaxLength(LanguageCodeLength);
        });

        b.Entity<Skip>(e =>
        {
            e.ToTable("skips");
            e.Property(x => x.LanguageCode).HasMaxLength(LanguageCodeLength);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode);
            e.HasIndex(x => new { x.UnitId, x.LanguageCode, x.UserId }).IsUnique();
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });
    }
}
