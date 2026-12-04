using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevicesApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StoreStateAsCanonicalNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // States were stored as enum member names; store the canonical API names instead so the
            // database, query strings and JSON share a single representation.
            migrationBuilder.Sql("""
                UPDATE devices SET state = CASE state
                    WHEN 'Available' THEN 'available'
                    WHEN 'InUse' THEN 'in-use'
                    WHEN 'Inactive' THEN 'inactive'
                    ELSE state
                END;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_devices_state",
                table: "devices",
                sql: "state IN ('available', 'in-use', 'inactive')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_devices_state",
                table: "devices");

            migrationBuilder.Sql("""
                UPDATE devices SET state = CASE state
                    WHEN 'available' THEN 'Available'
                    WHEN 'in-use' THEN 'InUse'
                    WHEN 'inactive' THEN 'Inactive'
                    ELSE state
                END;
                """);
        }
    }
}
