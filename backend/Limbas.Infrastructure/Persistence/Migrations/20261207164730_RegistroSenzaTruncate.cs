using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RegistroSenzaTruncate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE TRIGGER staff_actions_no_truncate BEFORE TRUNCATE ON limbas.staff_actions FOR EACH STATEMENT EXECUTE FUNCTION limbas.staff_actions_append_only();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS staff_actions_no_truncate ON limbas.staff_actions;");
        }
    }
}
