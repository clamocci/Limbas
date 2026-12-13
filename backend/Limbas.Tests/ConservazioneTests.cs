// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Auth;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Tests;

/// <summary>I tempi di conservazione dell'informativa (<see cref="Retention"/>), attraverso il giro di pulizia vero.</summary>
[Collection("pg")]
public class ConservazioneTests(PostgresFixture pg)
{
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private DateTimeOffset Months(int m) => _now.AddMonths(-m);

    private async Task Clean()
    {
        await using var db = pg.NewDb();
        await Cleanup.RunOnceAsync(db, _now, default);
    }

    private User NewUser(LimbasDb db)
    {
        var id = Guid.NewGuid();
        var u = new User { Id = id, Email = $"conserva-{id:N}@esempio.it", CreatedAt = Months(40), EmailConfirmedAt = Months(40) };
        db.Users.Add(u);
        return u;
    }

    private static Unit NewUnit(LimbasDb db, Guid project, bool addedByPeople = false)
    {
        var id = Guid.NewGuid();
        var unit = new Unit { Id = id, ProjectId = project, Text = $"[ESEMPIO] conserva {id:N}", Context = id.ToString("N"), AddedByPeople = addedByPeople, Active = false };
        db.Units.Add(unit);
        return unit;
    }

    private Proposal NewProposal(LimbasDb db, Unit unit, User author, ProposalStatus status, int months, ProposalOrigin origin = ProposalOrigin.User)
    {
        var p = new Proposal
        {
            Id = Guid.NewGuid(), UnitId = unit.Id, LanguageCode = "sdc", Text = $"[ESEMPIO] {Guid.NewGuid():N}", AuthorId = author.Id, Origin = origin,
            Status = status, CreatedAt = Months(months + 1), DecidedAt = Months(months), IsVariant = true,
        };
        db.Proposals.Add(p);
        db.ProposalEvents.Add(new ProposalEvent { Id = Guid.NewGuid(), ProposalId = p.Id, ToStatus = status, ActorId = author.Id, At = Months(months) });
        return p;
    }

    private Recording NewVoice(LimbasDb db, Proposal p, User author, RecordingStatus status)
    {
        var r = new Recording
        {
            Id = Guid.NewGuid(), ProposalId = p.Id, SubmittedProposalId = p.Id, AuthorId = author.Id, Status = status, Place = "Sassari",
            ConsentVersion = "[ESEMPIO]", ConsentAt = Months(30), CreatedAt = Months(30), DecidedAt = Months(25),
        };
        db.Recordings.Add(r);
        return r;
    }

    private Report NewReport(LimbasDb db, Proposal p, User reporter, int? closedMonths)
    {
        var r = new Report
        {
            Id = Guid.NewGuid(), ProposalId = p.Id, ReporterId = reporter.Id, Reason = ReportReasons.Other, CreatedAt = Months(40),
            ClosedAt = closedMonths is { } m ? Months(m) : null, Outcome = closedMonths is null ? null : "kept",
        };
        db.Reports.Add(r);
        return r;
    }

    [Fact]
    public async Task Le_proposte_rifiutate_da_24_mesi_se_ne_vanno_con_voci_sostegni_e_storia_e_il_resto_resta()
    {
        Proposal old, recent, imported, corrected, moved, approved, reported, closedReport;
        Unit added, listed;
        Recording oldVoice, movedVoice;
        await using (var db = pg.NewDb())
        {
            var user = NewUser(db);
            var backer = NewUser(db);
            added = NewUnit(db, WordProjects.LocalId, addedByPeople: true);
            listed = NewUnit(db, WordProjects.LocalId);
            old = NewProposal(db, added, user, ProposalStatus.Rejected, 25);
            db.WordDetails.Add(new WordDetail { ProposalId = old.Id, Meaning = "[ESEMPIO] significato" });
            db.Supports.Add(new Support { ProposalId = old.Id, UserId = backer.Id, CreatedAt = Months(26) });
            oldVoice = NewVoice(db, old, user, RecordingStatus.Rejected);
            recent = NewProposal(db, listed, user, ProposalStatus.Rejected, 23);
            imported = NewProposal(db, listed, user, ProposalStatus.Rejected, 30, ProposalOrigin.Import);
            corrected = NewProposal(db, listed, user, ProposalStatus.Rejected, 30);
            var child = NewProposal(db, listed, user, ProposalStatus.Approved, 30);
            child.OriginalProposalId = corrected.Id;
            approved = NewProposal(db, listed, user, ProposalStatus.Approved, 60);
            moved = NewProposal(db, listed, user, ProposalStatus.Rejected, 30);
            movedVoice = NewVoice(db, moved, user, RecordingStatus.Approved);
            movedVoice.ProposalId = approved.Id;      // la voce è passata a una forma approvata: la sua storia resta
            reported = NewProposal(db, listed, user, ProposalStatus.Rejected, 30);
            NewReport(db, reported, backer, null);
            closedReport = NewProposal(db, listed, user, ProposalStatus.Rejected, 30);
            NewReport(db, closedReport, backer, 25);      // chiusa da più di 24 mesi: se ne va prima, e la proposta con lei
            await db.SaveChangesAsync();
        }

        await Clean();

        await using (var db = pg.NewDb())
        {
            var left = (await db.Proposals.Where(p => p.UnitId == added.Id || p.UnitId == listed.Id).Select(p => p.Id).ToListAsync()).ToHashSet();
            Assert.DoesNotContain(old.Id, left);
            Assert.DoesNotContain(closedReport.Id, left);
            foreach (var kept in new[] { recent, imported, corrected, moved, approved, reported }) Assert.Contains(kept.Id, left);
            Assert.False(await db.Recordings.AnyAsync(r => r.Id == oldVoice.Id));
            Assert.True(await db.Recordings.AnyAsync(r => r.Id == movedVoice.Id));
            Assert.False(await db.ProposalEvents.AnyAsync(e => e.ProposalId == old.Id));
            Assert.False(await db.Supports.AnyAsync(s => s.ProposalId == old.Id));
            Assert.False(await db.WordDetails.AnyAsync(d => d.ProposalId == old.Id));
            Assert.True(await db.ProposalEvents.AnyAsync(e => e.ProposalId == approved.Id));
            Assert.False(await db.Units.AnyAsync(u => u.Id == added.Id));       // nata con la proposta, non ha più niente
            Assert.True(await db.Units.AnyAsync(u => u.Id == listed.Id));
        }
    }

    [Fact]
    public async Task Le_segnalazioni_chiuse_durano_24_mesi_dalla_chiusura_quelle_aperte_restano()
    {
        Report oldClosed, recentClosed, open;
        await using (var db = pg.NewDb())
        {
            var user = NewUser(db);
            var unit = NewUnit(db, WordProjects.LocalId);
            var p = NewProposal(db, unit, user, ProposalStatus.Approved, 40);
            oldClosed = NewReport(db, p, user, 25);
            recentClosed = NewReport(db, p, NewUser(db), 23);
            open = NewReport(db, p, NewUser(db), null);
            await db.SaveChangesAsync();
        }

        await Clean();

        await using (var db = pg.NewDb())
        {
            Assert.False(await db.Reports.AnyAsync(r => r.Id == oldClosed.Id));
            Assert.True(await db.Reports.AnyAsync(r => r.Id == recentClosed.Id));
            Assert.True(await db.Reports.AnyAsync(r => r.Id == open.Id));
        }
    }

    private CultureItem NewContribution(LimbasDb db, User user, string status, int months, Guid? author = null)
    {
        var item = new CultureItem
        {
            Id = "c-" + Guid.NewGuid().ToString("N")[..12], Kind = author is null ? CultureKinds.Rhyme : CultureKinds.Poem, Title = "[ESEMPIO]", LanguageCode = "sdc",
            Status = status, Active = false, SubmittedBy = user.Id, SubmittedAt = Months(months + 1), DecidedAt = Months(months), AuthorId = author,
            SourceFile = CultureContributions.SourceFile, License = CultureKinds.CcBySa, RightsConsentAt = Months(months + 1),
            RightsConsentVersion = CultureContributions.ConsentVersion, LoadedAt = Months(months + 1), UpdatedAt = Months(months),
        };
        db.CultureItems.Add(item);
        return item;
    }

    [Fact]
    public async Task I_contributi_di_cultura_rifiutati_da_24_mesi_se_ne_vanno_con_l_autore_rimasto_solo()
    {
        CultureItem old, recent, approved;
        CultureAuthor alone, shared;
        CultureReport oldReport;
        await using (var db = pg.NewDb())
        {
            var user = NewUser(db);
            CultureAuthor Author()
            {
                var key = Guid.NewGuid().ToString("N");
                var a = new CultureAuthor { Id = Guid.NewGuid(), Name = key, Place = "Sassari", NameKey = key, PlaceKey = "sassari", BornYear = 1900, CreatedAt = Months(30), UpdatedAt = Months(30) };
                db.CultureAuthors.Add(a);
                return a;
            }
            alone = Author();
            shared = Author();
            old = NewContribution(db, user, CultureStatus.Rejected, 25, alone.Id);
            NewContribution(db, user, CultureStatus.Rejected, 25, shared.Id);
            approved = NewContribution(db, user, CultureStatus.Approved, 60, shared.Id);
            recent = NewContribution(db, user, CultureStatus.Rejected, 23);
            oldReport = new CultureReport { Id = Guid.NewGuid(), ItemId = approved.Id, ReporterId = user.Id, Reason = CultureReportReasons.Other, CreatedAt = Months(40), ClosedAt = Months(25), Outcome = "kept" };
            db.CultureReports.Add(oldReport);
            db.CultureLines.Add(new CultureLine { ItemId = old.Id, Text = "[ESEMPIO]", Translation = "[ESEMPIO]" });
            await db.SaveChangesAsync();
        }

        await Clean();

        await using (var db = pg.NewDb())
        {
            Assert.False(await db.CultureItems.AnyAsync(i => i.Id == old.Id));
            Assert.False(await db.CultureLines.AnyAsync(l => l.ItemId == old.Id));
            Assert.True(await db.CultureItems.AnyAsync(i => i.Id == recent.Id));
            Assert.True(await db.CultureItems.AnyAsync(i => i.Id == approved.Id));
            Assert.False(await db.CultureAuthors.AnyAsync(a => a.Id == alone.Id));
            Assert.True(await db.CultureAuthors.AnyAsync(a => a.Id == shared.Id));
            Assert.False(await db.CultureReports.AnyAsync(r => r.Id == oldReport.Id));
        }
    }

    [Fact]
    public async Task Gli_inviti_non_accettati_durano_30_giorni()
    {
        var emails = Enumerable.Range(0, 3).Select(_ => $"invito-{Guid.NewGuid():N}@esempio.it").ToList();
        await using (var db = pg.NewDb())
        {
            CuratorInvitation Invite(string email, int days, bool accepted) => new()
            {
                Id = Guid.NewGuid(), Email = email, LanguageCode = "sdc", InvitedById = Guid.NewGuid(), CreatedAt = _now.AddDays(-days),
                ExpiresAt = _now.AddDays(7 - days), AcceptedAt = accepted ? _now.AddDays(1 - days) : null,
            };
            db.CuratorInvitations.AddRange(Invite(emails[0], 31, false), Invite(emails[1], 29, false), Invite(emails[2], 900, true));
            await db.SaveChangesAsync();
        }

        await Clean();

        await using (var db = pg.NewDb())
            Assert.Equal(emails.Skip(1).Order(), (await db.CuratorInvitations.Where(i => emails.Contains(i.Email)).Select(i => i.Email).ToListAsync()).Order());
    }

    [Fact]
    public async Task Il_registro_perde_solo_le_righe_piu_vecchie_di_24_mesi_e_il_database_non_ne_lascia_cancellare_altre()
    {
        var actor = Guid.NewGuid();
        StaffAction Row(int months) => new() { Id = Guid.NewGuid(), ActorId = actor, Kind = StaffActionKinds.ReportsClosed, At = Months(months) };
        var old = Row(25);
        var recent = Row(12);
        await using (var db = pg.NewDb())
        {
            db.StaffActions.AddRange(old, recent);
            await db.SaveChangesAsync();
        }

        await Clean();

        await using (var db = pg.NewDb())
        {
            Assert.Equal([recent.Id], await db.StaffActions.Where(a => a.ActorId == actor).Select(a => a.Id).ToListAsync());
            // le righe di prova si annullano: nel registro non si potrebbero più togliere
            await using var tx = await db.Database.BeginTransactionAsync();
            var almost = Row(23);
            db.StaffActions.Add(almost);
            await db.SaveChangesAsync();
            await tx.CreateSavepointAsync("prima");
            await Assert.ThrowsAnyAsync<Exception>(() => db.StaffActions.Where(a => a.Id == almost.Id).ExecuteDeleteAsync());
            await tx.RollbackToSavepointAsync("prima");
            await Assert.ThrowsAnyAsync<Exception>(() => db.StaffActions.Where(a => a.Id == recent.Id).ExecuteDeleteAsync());
            await tx.RollbackToSavepointAsync("prima");
            var tooOld = Row(30);
            db.StaffActions.Add(tooOld);
            await db.SaveChangesAsync();
            await tx.CreateSavepointAsync("vecchia");
            await Assert.ThrowsAnyAsync<Exception>(() => db.StaffActions.Where(a => a.Id == tooOld.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Reason, "altro")));
            await tx.RollbackToSavepointAsync("vecchia");
            Assert.Equal(1, await db.StaffActions.Where(a => a.Id == tooOld.Id).ExecuteDeleteAsync());
            await tx.RollbackAsync();
        }
    }
}
