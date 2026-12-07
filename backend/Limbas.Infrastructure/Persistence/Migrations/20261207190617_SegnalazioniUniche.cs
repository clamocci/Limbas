using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SegnalazioniUniche : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Se due invii insieme avevano già lasciato doppioni aperti, resta la prima e le altre si chiudono: nessuna riga si cancella.
            migrationBuilder.Sql("""
                UPDATE limbas.reports r SET "ClosedAt" = now(), "Outcome" = 'duplicate'
                WHERE r."ClosedAt" IS NULL AND EXISTS (SELECT 1 FROM limbas.reports o WHERE o."ClosedAt" IS NULL
                    AND o."ReporterId" = r."ReporterId" AND o."ProposalId" = r."ProposalId" AND o."RecordingId" IS NOT DISTINCT FROM r."RecordingId"
                    AND (o."CreatedAt", o."Id") < (r."CreatedAt", r."Id"));
                """);
            migrationBuilder.CreateIndex(
                name: "IX_reports_ReporterId_ProposalId_RecordingId",
                schema: "limbas",
                table: "reports",
                columns: new[] { "ReporterId", "ProposalId", "RecordingId" },
                unique: true,
                filter: "\"ClosedAt\" IS NULL")
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_reports_ReporterId_ProposalId_RecordingId",
                schema: "limbas",
                table: "reports");
        }
    }
}
