using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContributiDiCultura : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AuthorRelation",
                schema: "limbas",
                table: "culture_items",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DecidedAt",
                schema: "limbas",
                table: "culture_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DecidedBy",
                schema: "limbas",
                table: "culture_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DecisionNote",
                schema: "limbas",
                table: "culture_items",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginKind",
                schema: "limbas",
                table: "culture_items",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginNote",
                schema: "limbas",
                table: "culture_items",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RelationWord",
                schema: "limbas",
                table: "culture_items",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RightsConsentAt",
                schema: "limbas",
                table: "culture_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RightsConsentVersion",
                schema: "limbas",
                table: "culture_items",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowBio",
                schema: "limbas",
                table: "culture_items",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                schema: "limbas",
                table: "culture_items",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "approved");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAt",
                schema: "limbas",
                table: "culture_items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SubmittedBy",
                schema: "limbas",
                table: "culture_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "culture_reports",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ReporterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedById = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_culture_reports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_culture_reports_culture_items_ItemId",
                        column: x => x.ItemId,
                        principalSchema: "limbas",
                        principalTable: "culture_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_culture_reports_users_ClosedById",
                        column: x => x.ClosedById,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_culture_reports_users_ReporterId",
                        column: x => x.ReporterId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_culture_items_DecidedBy",
                schema: "limbas",
                table: "culture_items",
                column: "DecidedBy");

            migrationBuilder.CreateIndex(
                name: "IX_culture_items_Status_LanguageCode",
                schema: "limbas",
                table: "culture_items",
                columns: new[] { "Status", "LanguageCode" });

            migrationBuilder.CreateIndex(
                name: "IX_culture_items_SubmittedBy",
                schema: "limbas",
                table: "culture_items",
                column: "SubmittedBy");

            migrationBuilder.AddCheckConstraint(
                name: "ck_culture_items_contribution",
                schema: "limbas",
                table: "culture_items",
                sql: "(\"SourceFile\" = 'contributo' OR \"Status\" = 'approved') AND (\"SourceFile\" <> 'contributo' OR (\"RightsConsentAt\" IS NOT NULL AND \"RightsConsentVersion\" IS NOT NULL AND \"License\" = 'CC BY-SA 4.0'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_culture_items_origin",
                schema: "limbas",
                table: "culture_items",
                sql: "\"OriginKind\" IS NULL OR \"OriginKind\" IN ('quaderno','foglio','stampata','orale')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_culture_items_relation",
                schema: "limbas",
                table: "culture_items",
                sql: "\"AuthorRelation\" IS NULL OR \"AuthorRelation\" IN ('autore','erede','permesso','altro')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_culture_items_status",
                schema: "limbas",
                table: "culture_items",
                sql: "\"Status\" IN ('pending','approved','rejected','withdrawn','removed')");

            migrationBuilder.CreateIndex(
                name: "IX_culture_reports_ClosedById",
                schema: "limbas",
                table: "culture_reports",
                column: "ClosedById");

            migrationBuilder.CreateIndex(
                name: "IX_culture_reports_ItemId_ReporterId",
                schema: "limbas",
                table: "culture_reports",
                columns: new[] { "ItemId", "ReporterId" },
                unique: true,
                filter: "\"ClosedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_culture_reports_ReporterId",
                schema: "limbas",
                table: "culture_reports",
                column: "ReporterId");

            migrationBuilder.AddForeignKey(
                name: "FK_culture_items_users_DecidedBy",
                schema: "limbas",
                table: "culture_items",
                column: "DecidedBy",
                principalSchema: "limbas",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_culture_items_users_SubmittedBy",
                schema: "limbas",
                table: "culture_items",
                column: "SubmittedBy",
                principalSchema: "limbas",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_culture_items_users_DecidedBy",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropForeignKey(
                name: "FK_culture_items_users_SubmittedBy",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropTable(
                name: "culture_reports",
                schema: "limbas");

            migrationBuilder.DropIndex(
                name: "IX_culture_items_DecidedBy",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropIndex(
                name: "IX_culture_items_Status_LanguageCode",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropIndex(
                name: "IX_culture_items_SubmittedBy",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_culture_items_contribution",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_culture_items_origin",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_culture_items_relation",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_culture_items_status",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "AuthorRelation",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "DecidedAt",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "DecidedBy",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "DecisionNote",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "OriginKind",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "OriginNote",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "RelationWord",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "RightsConsentAt",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "RightsConsentVersion",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "ShowBio",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "Status",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                schema: "limbas",
                table: "culture_items");

            migrationBuilder.DropColumn(
                name: "SubmittedBy",
                schema: "limbas",
                table: "culture_items");
        }
    }
}
