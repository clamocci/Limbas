using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ImmagineProfilo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AvatarFile",
                schema: "limbas",
                table: "users",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_AvatarFile",
                schema: "limbas",
                table: "users",
                column: "AvatarFile",
                unique: true,
                filter: "\"AvatarFile\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_users_AvatarFile",
                schema: "limbas",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AvatarFile",
                schema: "limbas",
                table: "users");
        }
    }
}
