// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace Limbas.Tests;

/// <summary>Un PostgreSQL vero per tutta la raccolta di test, con lo schema applicato dalle migration.</summary>
public class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine").Build();
    public string ConnectionString => _pg.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        await using var db = NewDb();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _pg.DisposeAsync().AsTask();

    public LimbasDb NewDb() => new(new DbContextOptionsBuilder<LimbasDb>()
        .UseNpgsql(ConnectionString, n => n.MigrationsHistoryTable("__ef_migrations", LimbasDb.Schema)).Options);
}

[CollectionDefinition("pg")]
public class PgCollection : ICollectionFixture<PostgresFixture>;
