using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndiciPerRevisori : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_proposal_events_ActorId",
                schema: "limbas",
                table: "proposal_events");

            migrationBuilder.CreateIndex(
                name: "IX_staff_actions_ActorId_At",
                schema: "limbas",
                table: "staff_actions",
                columns: new[] { "ActorId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_recordings_DecidedById",
                schema: "limbas",
                table: "recordings",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_proposal_events_ActorId_At",
                schema: "limbas",
                table: "proposal_events",
                columns: new[] { "ActorId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_staff_actions_ActorId_At",
                schema: "limbas",
                table: "staff_actions");

            migrationBuilder.DropIndex(
                name: "IX_recordings_DecidedById",
                schema: "limbas",
                table: "recordings");

            migrationBuilder.DropIndex(
                name: "IX_proposal_events_ActorId_At",
                schema: "limbas",
                table: "proposal_events");

            migrationBuilder.CreateIndex(
                name: "IX_proposal_events_ActorId",
                schema: "limbas",
                table: "proposal_events",
                column: "ActorId");
        }
    }
}
