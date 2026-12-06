// SPDX-License-Identifier: AGPL-3.0-or-later
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Limbas.Infrastructure.Persistence;

/// <summary>Usata solo da `dotnet ef`; la stringa non è un segreto (database locale).</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<LimbasDb>
{
    public LimbasDb CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__LimbasDb")
                 ?? "Host=localhost;Port=15433;Database=limbas_dev;Username=limbas_api_user;Password=limbas_api_dev_password";
        var o = new DbContextOptionsBuilder<LimbasDb>()
            .UseNpgsql(cs, n => n.MigrationsHistoryTable("__ef_migrations", LimbasDb.Schema)).Options;
        return new LimbasDb(o);
    }
}
