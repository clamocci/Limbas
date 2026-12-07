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
        if (project is null || lang is null || !lang.ListedIn(project)) return null;

        var approved = await (
            from p in db.Proposals
            join u in db.Units on p.UnitId equals u.Id
            where u.ProjectId == project.Id && u.Active && p.LanguageCode == language && p.Status == ProposalStatus.Approved && !p.IsVariant
            select new { p.Id, p.UnitId, p.Text, p.AuthorId, p.OriginalProposalId, p.AuthorNameHidden, p.CuratorId }
        ).AsNoTracking().ToListAsync(ct);

        var unitIds = approved.Select(a => a.UnitId).ToList();
        var keys = await db.UnitKeys.AsNoTracking().Where(k => unitIds.Contains(k.UnitId)).ToListAsync(ct);
        var textByUnit = approved.ToDictionary(a => a.UnitId, a => a.Text);

        var entries = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            if (!entries.TryGetValue(k.App, out var app))
                entries[k.App] = app = new SortedDictionary<string, string>(StringComparer.Ordinal);
            app[k.Key] = textByUnit[k.UnitId];
        }

        var contributors = await ContributorsAsync(project.Id, language, ct);

        var json = JsonSerializer.Serialize(entries);
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
        return new CatalogResponse(slug, language, revision, project.SourceRevision, entries, contributors);
    }

    /// <summary>Ringraziamenti: chi ha proposto (e, se corretta, l'autore dell'originale), solo con il consenso.</summary>
    public async Task<List<string>> ContributorsAsync(Guid projectId, string language, CancellationToken ct)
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
        var contributors = await db.Users.AsNoTracking()
            .Where(u => authorIds.Contains(u.Id) && u.ShowName && u.ConsentAt != null && u.Nickname != null && !u.IsSuspended)
            .Select(u => u.Nickname!).Distinct().ToListAsync(ct);
        contributors.Sort(StringComparer.Ordinal);
        return contributors;
    }
}
