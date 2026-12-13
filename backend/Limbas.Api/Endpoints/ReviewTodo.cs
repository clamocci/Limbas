// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Api.Endpoints;

/// <summary>
/// Le cose da fare in revisione, lingua per lingua: per il curatore le proposte e i contributi di Cultura in attesa delle sue lingue;
/// le segnalazioni aperte delle sue lingue, o di tutte per chi amministra. La stessa conta serve al numero in testata e al riepilogo.
/// </summary>
internal sealed record ReviewTodo(List<string> Curated, Dictionary<string, int> Pending, Dictionary<string, int> Reports,
    Dictionary<string, int> Culture, Dictionary<string, int> CultureReports)
{
    public int Total => Pending.Values.Sum() + Reports.Values.Sum() + Culture.Values.Sum() + CultureReports.Values.Sum();

    /// <summary>Le proposte che aspettano: anche quelle di una parola nuova, spenta finché non ha una forma approvata.</summary>
    public static IQueryable<Proposal> Waiting(LimbasDb db, List<string> languages) => db.Proposals.AsNoTracking()
        .Where(p => languages.Contains(p.LanguageCode) && p.Status == ProposalStatus.Pending && db.Units.Any(u => u.Id == p.UnitId && (u.Active || u.AddedByPeople)));

    public static async Task<ReviewTodo> LoadAsync(LimbasDb db, User user, CancellationToken ct)
    {
        var mine = await db.Curators.Where(c => c.UserId == user.Id).Select(c => c.LanguageCode).ToListAsync(ct);
        var all = user.IsAdmin;
        var pending = await Waiting(db, mine).GroupBy(p => p.LanguageCode).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N, ct);
        var culture = await db.CultureItems.AsNoTracking().Where(i => mine.Contains(i.LanguageCode) && i.Status == CultureStatus.Pending && i.SubmittedBy != user.Id)   // i propri non li può decidere
            .GroupBy(i => i.LanguageCode).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N, ct);
        // Una voce per bersaglio, come nell'elenco delle segnalazioni.
        var reports = (await (from r in db.Reports.AsNoTracking()
                              join p in db.Proposals on r.ProposalId equals p.Id
                              where r.ClosedAt == null && (all || mine.Contains(p.LanguageCode))
                              select new { p.LanguageCode, r.ProposalId, r.RecordingId }).Distinct().ToListAsync(ct))
            .GroupBy(x => x.LanguageCode).ToDictionary(g => g.Key, g => g.Count());
        var cultureReports = (await (from r in db.CultureReports.AsNoTracking()
                                     join i in db.CultureItems on r.ItemId equals i.Id
                                     where r.ClosedAt == null && i.Status == CultureStatus.Approved && i.Active && (all || mine.Contains(i.LanguageCode))
                                     select new { i.LanguageCode, r.ItemId }).Distinct().ToListAsync(ct))
            .GroupBy(x => x.LanguageCode).ToDictionary(g => g.Key, g => g.Count());
        return new ReviewTodo(mine, pending, reports, culture, cultureReports);
    }
}
