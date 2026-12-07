using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccessoMacondo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_external_logins_provider",
                schema: "limbas",
                table: "external_logins");

            migrationBuilder.AddCheckConstraint(
                name: "ck_external_logins_provider",
                schema: "limbas",
                table: "external_logins",
                sql: "\"Provider\" IN ('google','apple','macondo')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_external_logins_provider",
                schema: "limbas",
                table: "external_logins");

            migrationBuilder.AddCheckConstraint(
                name: "ck_external_logins_provider",
                schema: "limbas",
                table: "external_logins",
                sql: "\"Provider\" IN ('google','apple')");
        }
    }
}
