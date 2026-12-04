using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevicesApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:CollationDefinition:case_insensitive", "und-u-ks-level2,und-u-ks-level2,icu,False");

            migrationBuilder.CreateTable(
                name: "devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    brand = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "case_insensitive"),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    creation_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_devices", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_devices_brand",
                table: "devices",
                column: "brand");

            migrationBuilder.CreateIndex(
                name: "ix_devices_creation_time_id",
                table: "devices",
                columns: new[] { "creation_time", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_devices_state",
                table: "devices",
                column: "state");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "devices");

            // EF does not drop collations it created through a database annotation.
            migrationBuilder.Sql("DROP COLLATION IF EXISTS case_insensitive;");
        }
    }
}
