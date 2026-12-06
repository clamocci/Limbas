// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Persistence;

public class LimbasDb(DbContextOptions<LimbasDb> options) : DbContext(options)
{
    public const string Schema = "limbas";

    public DbSet<Language> Languages => Set<Language>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Curator> Curators => Set<Curator>();
    public DbSet<LoginToken> LoginTokens => Set<LoginToken>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<UnitKey> UnitKeys => Set<UnitKey>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<Support> Supports => Set<Support>();
    public DbSet<Skip> Skips => Set<Skip>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(Schema);

        b.Entity<Language>(e =>
        {
            e.ToTable("languages");
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(3);
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasData(
                new Language { Code = "sdc", Name = "Sassarese", OpenForProposals = true },
                new Language { Code = "src", Name = "Logudorese" },
                new Language { Code = "sro", Name = "Campidanese" },
                new Language { Code = "sdn", Name = "Gallurese" });
        });

        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.Nickname).HasMaxLength(60);
        });

        b.Entity<Curator>(e =>
        {
            e.ToTable("curators");
            e.HasKey(x => new { x.UserId, x.LanguageCode });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode);
        });

        b.Entity<LoginToken>(e =>
        {
            e.ToTable("login_tokens");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<Project>(e =>
        {
            e.ToTable("projects");
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasData(new Project { Id = new Guid("00000000-0000-0000-0000-00000000a001"), Slug = "macondo", Name = "Macondo" });
        });

        b.Entity<Unit>(e =>
        {
            e.ToTable("units");
            e.HasIndex(x => new { x.ProjectId, x.Text, x.Context }).IsUnique();
            e.Property(x => x.Context).HasDefaultValue("");
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
            e.HasMany(x => x.Keys).WithOne().HasForeignKey(k => k.UnitId);
        });

        b.Entity<UnitKey>(e =>
        {
            e.ToTable("unit_keys");
            e.HasIndex(x => new { x.ProjectId, x.App, x.Key }).IsUnique();
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
        });

        b.Entity<Proposal>(e =>
        {
            e.ToTable("proposals");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Origin).HasConversion<string>().HasMaxLength(20);
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
            e.HasOne<Language>().WithMany().HasForeignKey(x => x.LanguageCode);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AuthorId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CuratorId);
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.OriginalProposalId);
            // Al massimo una proposta approvata per unità e lingua, imposto dal database.
            e.HasIndex(x => new { x.UnitId, x.LanguageCode })
                .IsUnique()
                .HasFilter("\"Status\" = 'Approved'")
                .HasDatabaseName("ux_proposals_one_approved");
            e.HasIndex(x => new { x.LanguageCode, x.Status });
        });

        b.Entity<Support>(e =>
        {
            e.ToTable("supports");
            e.HasKey(x => new { x.ProposalId, x.UserId });
            e.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });

        b.Entity<Skip>(e =>
        {
            e.ToTable("skips");
            e.HasIndex(x => new { x.UnitId, x.LanguageCode, x.UserId }).IsUnique();
            e.HasOne<Unit>().WithMany().HasForeignKey(x => x.UnitId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId);
        });
    }
}
