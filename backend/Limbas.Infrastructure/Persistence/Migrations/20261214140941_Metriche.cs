// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Limbas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Metriche : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "metric_daily",
                schema: "limbas",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Metric = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Dim1 = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Dim2 = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_metric_daily", x => new { x.Day, x.Metric, x.Dim1, x.Dim2 });
                });

            migrationBuilder.CreateTable(
                name: "metric_daily_visitors",
                schema: "limbas",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Scope = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Visitors = table.Column<int>(type: "integer", nullable: false),
                    Restarted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_metric_daily_visitors", x => new { x.Day, x.Scope });
                });

            migrationBuilder.CreateTable(
                name: "search_daily",
                schema: "limbas",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Term = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Found = table.Column<bool>(type: "boolean", nullable: false),
                    Matched = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    HomeCount = table.Column<int>(type: "integer", nullable: false),
                    Visitors = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_search_daily", x => new { x.Day, x.Term, x.Found, x.Matched });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "metric_daily",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "metric_daily_visitors",
                schema: "limbas");

            migrationBuilder.DropTable(
                name: "search_daily",
                schema: "limbas");
        }
    }
}
