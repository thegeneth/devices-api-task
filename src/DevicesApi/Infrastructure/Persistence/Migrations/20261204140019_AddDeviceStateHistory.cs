using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DevicesApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDeviceStateHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "device_state_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    to_state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_device_state_history", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_device_state_history_device_id_changed_at",
                table: "device_state_history",
                columns: new[] { "device_id", "changed_at" });

            // Seed the history with the current state of existing devices.
            migrationBuilder.Sql("""
                INSERT INTO device_state_history (device_id, from_state, to_state, changed_at)
                SELECT id, NULL, state, creation_time FROM devices;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "device_state_history");
        }
    }
}
