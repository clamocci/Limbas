// SPDX-License-Identifier: AGPL-3.0-or-later
﻿using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Iniziale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "limbas");

            migrationBuilder.CreateTable(
                name: "languages",
                schema: "limbas",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OpenForProposals = table.Column<bool>(type: "boolean", nullable: false),
                    OrthographyRules = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_languages", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "projects",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    UploadTokenHash = table.Column<string>(type: "text", nullable: true),
                    SourceRevision = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_projects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    Nickname = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    ShowName = table.Column<bool>(type: "boolean", nullable: false),
                    IsAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    IsSuspended = table.Column<bool>(type: "boolean", nullable: false),
                    ConsentVersion = table.Column<string>(type: "text", nullable: true),
                    ConsentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "units",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    Context = table.Column<string>(type: "text", nullable: false, defaultValue: ""),
                    Section = table.Column<string>(type: "text", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: true),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_units", x => x.Id);
                    table.ForeignKey(
                        name: "FK_units_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "limbas",
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "curators",
                schema: "limbas",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LanguageCode = table.Column<string>(type: "character varying(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_curators", x => new { x.UserId, x.LanguageCode });
                    table.ForeignKey(
                        name: "FK_curators_languages_LanguageCode",
                        column: x => x.LanguageCode,
                        principalSchema: "limbas",
                        principalTable: "languages",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_curators_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "login_tokens",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "text", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_login_tokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_login_tokens_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "proposals",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    LanguageCode = table.Column<string>(type: "character varying(3)", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    RejectionReason = table.Column<string>(type: "text", nullable: true),
                    CuratorId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OriginalProposalId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_proposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_proposals_languages_LanguageCode",
                        column: x => x.LanguageCode,
                        principalSchema: "limbas",
                        principalTable: "languages",
                        principalColumn: "Code",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_proposals_proposals_OriginalProposalId",
                        column: x => x.OriginalProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_proposals_units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "limbas",
                        principalTable: "units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_proposals_users_AuthorId",
                        column: x => x.AuthorId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_proposals_users_CuratorId",
                        column: x => x.CuratorId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "skips",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    LanguageCode = table.Column<string>(type: "text", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_skips", x => x.Id);
                    table.ForeignKey(
                        name: "FK_skips_units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "limbas",
                        principalTable: "units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_skips_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "unit_keys",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    App = table.Column<string>(type: "text", nullable: false),
                    Key = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unit_keys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_unit_keys_projects_ProjectId",
                        column: x => x.ProjectId,
                        principalSchema: "limbas",
                        principalTable: "projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_unit_keys_units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "limbas",
                        principalTable: "units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "supports",
                schema: "limbas",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_supports", x => new { x.ProposalId, x.UserId });
                    table.ForeignKey(
                        name: "FK_supports_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_supports_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "languages",
                columns: new[] { "Code", "Name", "OpenForProposals", "OrthographyRules" },
                values: new object[,]
                {
                    { "sdc", "Sassarese", true, null },
                    { "sdn", "Gallurese", false, null },
                    { "src", "Logudorese", false, null },
                    { "sro", "Campidanese", false, null }
                });

            migrationBuilder.InsertData(
                schema: "limbas",
                table: "projects",
                columns: new[] { "Id", "Name", "Slug", "SourceRevision", "UploadTokenHash" },
                values: new object[] { new Guid("00000000-0000-0000-0000-00000000a001"), "Macondo", "macondo", null, null });

            migrationBuilder.CreateIndex(
                name: "IX_curators_LanguageCode",
                schema: "limbas",
                table: "curators",
                column: "LanguageCode");

            migrationBuilder.CreateIndex(
                name: "IX_login_tokens_TokenHash",
                schema: "limbas",
                table: "login_tokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_login_tokens_UserId",
                schema: "limbas",
                table: "login_tokens",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_projects_Slug",
                schema: "limbas",
                table: "projects",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_proposals_AuthorId",
                schema: "limbas",
                table: "proposals",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_proposals_CuratorId",
                schema: "limbas",
                table: "proposals",
                column: "CuratorId");

            migrationBuilder.CreateIndex(
                name: "IX_proposals_LanguageCode_Status",
                schema: "limbas",
                table: "proposals",
                columns: new[] { "LanguageCode", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_proposals_OriginalProposalId",
                schema: "limbas",
                table: "proposals",
                column: "OriginalProposalId");

            migrationBuilder.CreateIndex(
                name: "ux_proposals_one_approved",
                schema: "limbas",
                table: "proposals",
                columns: new[] { "UnitId", "LanguageCode" },
                unique: true,
                filter: "\"Status\" = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "IX_skips_UnitId_LanguageCode_UserId",
                schema: "limbas",
                table: "skips",
                columns: new[] { "UnitId", "LanguageCode", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_skips_UserId",
                schema: "limbas",
                table: "skips",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_supports_UserId",
                schema: "limbas",
                table: "supports",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_unit_keys_ProjectId_App_Key",
                schema: "limbas",
                table: "unit_keys",
                columns: new[] { "ProjectId", "App", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_unit_keys_UnitId",
                schema: "limbas",
                table: "unit_keys",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_units_ProjectId_Text_Context",
                schema: "limbas",
                table: "units",
                columns: new[] { "ProjectId", "Text", "Context" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_Email",
                schema: "limbas",
                table: "users",
                column: "Email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "curators",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "login_tokens",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "skips",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "supports",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "unit_keys",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "proposals",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "languages",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "units",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "users",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "projects",
                schema: "limbas");
        }
    }
}
