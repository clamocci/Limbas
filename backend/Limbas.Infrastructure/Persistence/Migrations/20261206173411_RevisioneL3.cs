// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RevisioneL3 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EmailConfirmedAt",
                schema: "limbas",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SkippedAt",
                schema: "limbas",
                table: "skips",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            // Chi è già entrato (ha un profilo o una sessione) è già confermato.
            migrationBuilder.Sql(@"UPDATE limbas.users SET ""EmailConfirmedAt"" = ""CreatedAt""
                WHERE ""ConsentAt"" IS NOT NULL OR EXISTS (SELECT 1 FROM limbas.sessions s WHERE s.""UserId"" = users.""Id"");");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EmailConfirmedAt",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "SkippedAt",
                schema: "limbas",
                table: "skips");
        }
    }
}
