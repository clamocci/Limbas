// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Limbas.Contracts;
using Limbas.Domain;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Limbas.Infrastructure.Macondo;

/// <summary>GET /v1/catalogs/{slug}/{lingua}/latest: solo unità attive con traduzione approvata.</summary>
public class CatalogBuilder(LimbasDb db)
{
    public async Task<CatalogResponse?> BuildAsync(string slug, string language, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Slug == slug, ct);
        var lang = await db.Languages.AsNoTracking().SingleOrDefaultAsync(l => l.Code == language, ct);
        // Il corso non è un catalogo: le sue schede si leggono solo da /v1/course.
        if (project is null || lang is null || !lang.ListedIn(project) || project.Slug == CourseProject.Slug) return null;

        var approved = await (
            from p in db.Proposals
            join u in db.Units on p.UnitId equals u.Id
            where u.ProjectId == project.Id && u.Active && p.LanguageCode == language && p.Status == ProposalStatus.Approved && !p.IsVariant
            select new { p.Id, p.UnitId, p.Text, SourceText = u.Text, p.AuthorId, p.OriginalProposalId, p.AuthorNameHidden, p.CuratorId }
        ).AsNoTracking().ToListAsync(ct);

        var unitIds = approved.Select(a => a.UnitId).ToList();
        var keys = await db.UnitKeys.AsNoTracking().Where(k => unitIds.Contains(k.UnitId)).ToListAsync(ct);
        var textByUnit = approved.ToDictionary(a => a.UnitId, a => a.Text);
        var sourceByUnit = approved.ToDictionary(a => a.UnitId, a => a.SourceText);

        var entries = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        var sources = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            if (!entries.TryGetValue(k.App, out var app))
            {
                entries[k.App] = app = new SortedDictionary<string, string>(StringComparer.Ordinal);
                sources[k.App] = new SortedDictionary<string, string>(StringComparer.Ordinal);
            }
            app[k.Key] = textByUnit[k.UnitId];
            sources[k.App][k.Key] = sourceByUnit[k.UnitId];
        }

        var contributors = await ContributorsAsync(project.Id, language, ct);

        var json = JsonSerializer.Serialize(entries);
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
        return new CatalogResponse(slug, language, revision, project.SourceRevision, entries, contributors, sources);
    }

    /// <summary>Ringraziamenti: chi ha proposto (e, se corretta, l'autore dell'originale), solo con il consenso.</summary>
    public async Task<List<string>> ContributorsAsync(Guid projectId, string language, CancellationToken ct)
    {
        var contributors = (await ContributorUsersAsync(projectId, language, ct)).Select(u => u.Nickname!).Distinct().ToList();
        contributors.Sort(StringComparer.Ordinal);
        return contributors;
    }

    /// <summary>
    /// Le stesse persone dei ringraziamenti, con la chiave dell'immagine di profilo (se l'hanno messa): compaiono col soprannome,
    /// quindi anche l'immagine è pubblica, e non c'è nessun altro posto dove lo sia. Una persona per soprannome.
    /// </summary>
    public async Task<List<(string Name, string? Avatar)>> ContributorPeopleAsync(Guid projectId, string language, CancellationToken ct)
    {
        var users = await ContributorUsersAsync(projectId, language, ct);
        return users.GroupBy(u => u.Nickname!).Select(g => (Name: g.Key, Avatar: g.Select(u => u.AvatarFile).FirstOrDefault(a => a != null)))
            .OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
    }

    private async Task<List<User>> ContributorUsersAsync(Guid projectId, string language, CancellationToken ct)
    {
        var approved = await (
            from p in db.Proposals
            join u in db.Units on p.UnitId equals u.Id
            where u.ProjectId == projectId && u.Active && p.LanguageCode == language && p.Status == ProposalStatus.Approved
            select new { p.AuthorId, p.OriginalProposalId, p.AuthorNameHidden }
        ).AsNoTracking().ToListAsync(ct);
        var originalIds = approved.Where(a => a.OriginalProposalId != null).Select(a => a.OriginalProposalId!.Value).ToList();
        var originals = await db.Proposals.AsNoTracking().Where(p => originalIds.Contains(p.Id))
            .Select(p => new { p.Id, p.AuthorId, p.AuthorNameHidden }).ToListAsync(ct);
        var authorIds = approved.Where(a => a.AuthorId != null && !a.AuthorNameHidden).Select(a => a.AuthorId!.Value)
            .Concat(originals.Where(o => o.AuthorId != null && !o.AuthorNameHidden).Select(o => o.AuthorId!.Value))
            .Distinct().ToList();
        return await db.Users.AsNoTracking()
            .Where(u => authorIds.Contains(u.Id) && u.ShowName && u.ConsentAt != null && u.Nickname != null && !u.IsSuspended)
            .OrderBy(u => u.Id).ToListAsync(ct);
    }
}
