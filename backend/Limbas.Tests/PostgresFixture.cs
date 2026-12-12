// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace Limbas.Tests;

/// <summary>Un PostgreSQL vero per tutta la raccolta di test, con lo schema applicato dalle migration.</summary>
public class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private const string AppPassword = "limbas_app_prova";
    /// <summary>Con il ruolo `limbas_app` (non superutente), come l'API in produzione: una migration che richiede il superutente fa fallire i test.</summary>
    public string ConnectionString => new Npgsql.NpgsqlConnectionStringBuilder(_pg.GetConnectionString()) { Username = "limbas_app", Password = AppPassword }.ConnectionString;

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        // Gli stessi ruoli del deploy (deploy/postgres/init/ruoli.psql), eseguiti dall'amministrazione del container.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "deploy", "postgres", "init", "ruoli.psql"))) dir = dir.Parent;
        var psql = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("deploy/postgres/init/ruoli.psql"), "deploy", "postgres", "init", "ruoli.psql");
        await _pg.CopyAsync(await File.ReadAllBytesAsync(psql), "/tmp/ruoli.psql");
        var roles = await _pg.ExecAsync(["sh", "-c", $"LIMBAS_APP_PASSWORD={AppPassword} psql -v ON_ERROR_STOP=1 -U postgres -d postgres -f /tmp/ruoli.psql"]);
        if (roles.ExitCode != 0) throw new InvalidOperationException("ruoli.psql: " + roles.Stderr + roles.Stdout);
        await using var db = NewDb();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _pg.DisposeAsync().AsTask();

    public LimbasDb NewDb() => new(new DbContextOptionsBuilder<LimbasDb>()
        .UseNpgsql(ConnectionString, n => n.MigrationsHistoryTable("__ef_migrations", LimbasDb.Schema)).Options);
}

[CollectionDefinition("pg")]
public class PgCollection : ICollectionFixture<PostgresFixture>;
