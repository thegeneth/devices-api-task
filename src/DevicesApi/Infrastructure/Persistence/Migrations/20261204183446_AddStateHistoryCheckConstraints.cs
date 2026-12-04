using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevicesApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStateHistoryCheckConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "ck_device_state_history_from_state",
                table: "device_state_history",
                sql: "from_state IS NULL OR from_state IN ('available', 'in-use', 'inactive')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_device_state_history_to_state",
                table: "device_state_history",
                sql: "to_state IN ('available', 'in-use', 'inactive')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_device_state_history_from_state",
                table: "device_state_history");

            migrationBuilder.DropCheckConstraint(
                name: "ck_device_state_history_to_state",
                table: "device_state_history");
        }
    }
}
