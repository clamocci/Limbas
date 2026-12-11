using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccessoConPassword : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedLoginCount",
                schema: "limbas",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FailedLoginWindowStart",
                schema: "limbas",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LockedUntil",
                schema: "limbas",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PasswordChangedAt",
                schema: "limbas",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PasswordHash",
                schema: "limbas",
                table: "users",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Username",
                schema: "limbas",
                table: "users",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Purpose",
                schema: "limbas",
                table: "login_tokens",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "login");

            migrationBuilder.CreateIndex(
                name: "IX_users_Username",
                schema: "limbas",
                table: "users",
                column: "Username",
                unique: true,
                filter: "\"Username\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_username_format",
                schema: "limbas",
                table: "users",
                sql: "\"Username\" IS NULL OR \"Username\" ~ '^[a-z0-9._-]{3,30}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_users_Username",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_users_username_format",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "FailedLoginCount",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "FailedLoginWindowStart",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "LockedUntil",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "PasswordChangedAt",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "PasswordHash",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "Username",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "Purpose",
                schema: "limbas",
                table: "login_tokens");
        }
    }
}
