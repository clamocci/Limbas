// SPDX-License-Identifier: AGPL-3.0-or-later
using Limbas.Infrastructure;
using Limbas.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

// In sviluppo e nei contenitori locali lo schema si applica da solo all'avvio.
if (builder.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<LimbasDb>().Database.MigrateAsync();
}

app.MapGet("/health", async (LimbasDb db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "ok" })
        : Results.Json(new { status = "database_unreachable" }, statusCode: 503));

app.Run();

public partial class Program;
