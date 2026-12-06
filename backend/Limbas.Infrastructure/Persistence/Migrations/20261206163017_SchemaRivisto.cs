// SPDX-License-Identifier: AGPL-3.0-or-later
﻿using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SchemaRivisto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Funzione immutabile (il database è sempre UTF8): serve alla colonna generata di units.
            migrationBuilder.Sql(@"CREATE OR REPLACE FUNCTION limbas.text_hash(t text) RETURNS text
                LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
                AS $$ SELECT encode(sha256(convert_to(t, 'UTF8')), 'hex') $$;");

            migrationBuilder.DropForeignKey(
                name: "FK_proposals_languages_LanguageCode",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropForeignKey(
                name: "FK_proposals_units_UnitId",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropForeignKey(
                name: "FK_unit_keys_projects_ProjectId",
                schema: "limbas",
                table: "unit_keys");

            migrationBuilder.DropForeignKey(
                name: "FK_unit_keys_units_UnitId",
                schema: "limbas",
                table: "unit_keys");

            migrationBuilder.DropForeignKey(
                name: "FK_units_projects_ProjectId",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropIndex(
                name: "IX_users_Email",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_units_ProjectId_Text_Context",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropIndex(
                name: "IX_unit_keys_UnitId",
                schema: "limbas",
                table: "unit_keys");

            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "skips",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<bool>(
                name: "AuthorNameHidden",
                schema: "limbas",
                table: "proposals",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedEmail",
                schema: "limbas",
                table: "users",
                type: "text",
                nullable: true,
                computedColumnSql: "lower(btrim(\"Email\"))",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "TextHash",
                schema: "limbas",
                table: "units",
                type: "text",
                nullable: true,
                computedColumnSql: "limbas.text_hash(\"Text\")",
                stored: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_units_Id_ProjectId",
                schema: "limbas",
                table: "units",
                columns: new[] { "Id", "ProjectId" });

            migrationBuilder.CreateTable(
                name: "proposal_events",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    ToStatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "text", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_proposal_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_proposal_events_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_proposal_events_users_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_users_NormalizedEmail",
                schema: "limbas",
                table: "users",
                column: "NormalizedEmail",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_units_ProjectId_TextHash_Context",
                schema: "limbas",
                table: "units",
                columns: new[] { "ProjectId", "TextHash", "Context" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_unit_keys_UnitId_ProjectId",
                schema: "limbas",
                table: "unit_keys",
                columns: new[] { "UnitId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_skips_LanguageCode",
                schema: "limbas",
                table: "skips",
                column: "LanguageCode");

            migrationBuilder.CreateIndex(
                name: "IX_proposal_events_ActorId",
                schema: "limbas",
                table: "proposal_events",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_proposal_events_ProposalId",
                schema: "limbas",
                table: "proposal_events",
                column: "ProposalId");

            migrationBuilder.AddForeignKey(
                name: "FK_proposals_languages_LanguageCode",
                schema: "limbas",
                table: "proposals",
                column: "LanguageCode",
                principalSchema: "limbas",
                principalTable: "languages",
                principalColumn: "Code",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_proposals_units_UnitId",
                schema: "limbas",
                table: "proposals",
                column: "UnitId",
                principalSchema: "limbas",
                principalTable: "units",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_skips_languages_LanguageCode",
                schema: "limbas",
                table: "skips",
                column: "LanguageCode",
                principalSchema: "limbas",
                principalTable: "languages",
                principalColumn: "Code",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_unit_keys_units_UnitId_ProjectId",
                schema: "limbas",
                table: "unit_keys",
                columns: new[] { "UnitId", "ProjectId" },
                principalSchema: "limbas",
                principalTable: "units",
                principalColumns: new[] { "Id", "ProjectId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_units_projects_ProjectId",
                schema: "limbas",
                table: "units",
                column: "ProjectId",
                principalSchema: "limbas",
                principalTable: "projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_proposals_languages_LanguageCode",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropForeignKey(
                name: "FK_proposals_units_UnitId",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.DropForeignKey(
                name: "FK_skips_languages_LanguageCode",
                schema: "limbas",
                table: "skips");

            migrationBuilder.DropForeignKey(
                name: "FK_unit_keys_units_UnitId_ProjectId",
                schema: "limbas",
                table: "unit_keys");

            migrationBuilder.DropForeignKey(
                name: "FK_units_projects_ProjectId",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropTable(
                name: "proposal_events",
                schema: "limbas");

            migrationBuilder.DropIndex(
                name: "IX_users_NormalizedEmail",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_units_Id_ProjectId",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropIndex(
                name: "IX_units_ProjectId_TextHash_Context",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropIndex(
                name: "IX_unit_keys_UnitId_ProjectId",
                schema: "limbas",
                table: "unit_keys");

            migrationBuilder.DropIndex(
                name: "IX_skips_LanguageCode",
                schema: "limbas",
                table: "skips");

            migrationBuilder.DropColumn(
                name: "NormalizedEmail",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "TextHash",
                schema: "limbas",
                table: "units");

            migrationBuilder.DropColumn(
                name: "AuthorNameHidden",
                schema: "limbas",
                table: "proposals");

            migrationBuilder.AlterColumn<string>(
                name: "LanguageCode",
                schema: "limbas",
                table: "skips",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(3)",
                oldMaxLength: 3);

            migrationBuilder.CreateIndex(
                name: "IX_users_Email",
                schema: "limbas",
                table: "users",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_units_ProjectId_Text_Context",
                schema: "limbas",
                table: "units",
                columns: new[] { "ProjectId", "Text", "Context" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_unit_keys_UnitId",
                schema: "limbas",
                table: "unit_keys",
                column: "UnitId");

            migrationBuilder.AddForeignKey(
                name: "FK_proposals_languages_LanguageCode",
                schema: "limbas",
                table: "proposals",
                column: "LanguageCode",
                principalSchema: "limbas",
                principalTable: "languages",
                principalColumn: "Code",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_proposals_units_UnitId",
                schema: "limbas",
                table: "proposals",
                column: "UnitId",
                principalSchema: "limbas",
                principalTable: "units",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_unit_keys_projects_ProjectId",
                schema: "limbas",
                table: "unit_keys",
                column: "ProjectId",
                principalSchema: "limbas",
                principalTable: "projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_unit_keys_units_UnitId",
                schema: "limbas",
                table: "unit_keys",
                column: "UnitId",
                principalSchema: "limbas",
                principalTable: "units",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_units_projects_ProjectId",
                schema: "limbas",
                table: "units",
                column: "ProjectId",
                principalSchema: "limbas",
                principalTable: "projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS limbas.text_hash(text);");
        }
    }
}
