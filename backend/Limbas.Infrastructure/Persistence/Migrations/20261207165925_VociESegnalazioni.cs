using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VociESegnalazioni : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RecordingId",
                schema: "limbas",
                table: "staff_actions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                schema: "limbas",
                table: "proposals",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "recordings",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmittedProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Place = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    OtherSpeaker = table.Column<bool>(type: "boolean", nullable: false),
                    ConsentVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ConsentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DurationMs = table.Column<int>(type: "integer", nullable: false),
                    FileName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DecidedById = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recordings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_recordings_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_recordings_proposals_SubmittedProposalId",
                        column: x => x.SubmittedProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_recordings_users_AuthorId",
                        column: x => x.AuthorId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "reports",
                schema: "limbas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordingId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReporterId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedById = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_reports_proposals_ProposalId",
                        column: x => x.ProposalId,
                        principalSchema: "limbas",
                        principalTable: "proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reports_recordings_RecordingId",
                        column: x => x.RecordingId,
                        principalSchema: "limbas",
                        principalTable: "recordings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_reports_users_ReporterId",
                        column: x => x.ReporterId,
                        principalSchema: "limbas",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_recordings_AuthorId",
                schema: "limbas",
                table: "recordings",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_recordings_ProposalId",
                schema: "limbas",
                table: "recordings",
                column: "ProposalId");

            migrationBuilder.CreateIndex(
                name: "IX_recordings_Status",
                schema: "limbas",
                table: "recordings",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_recordings_SubmittedProposalId",
                schema: "limbas",
                table: "recordings",
                column: "SubmittedProposalId");

            migrationBuilder.CreateIndex(
                name: "IX_reports_ClosedAt",
                schema: "limbas",
                table: "reports",
                column: "ClosedAt");

            migrationBuilder.CreateIndex(
                name: "IX_reports_ProposalId",
                schema: "limbas",
                table: "reports",
                column: "ProposalId");

            migrationBuilder.CreateIndex(
                name: "IX_reports_RecordingId",
                schema: "limbas",
                table: "reports",
                column: "RecordingId");

            migrationBuilder.CreateIndex(
                name: "IX_reports_ReporterId",
                schema: "limbas",
                table: "reports",
                column: "ReporterId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reports",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "recordings",
                schema: "limbas");

            migrationBuilder.DropColumn(
                name: "RecordingId",
                schema: "limbas",
                table: "staff_actions");

            migrationBuilder.DropColumn(
                name: "Source",
                schema: "limbas",
                table: "proposals");
        }
    }
}
