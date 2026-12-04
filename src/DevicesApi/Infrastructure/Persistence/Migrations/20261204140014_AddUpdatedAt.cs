using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevicesApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUpdatedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: true);

            // Existing rows have never been updated: their last change is their creation.
            migrationBuilder.Sql("UPDATE devices SET updated_at = creation_time;");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "updated_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "updated_at",
                table: "devices");
        }
    }
}
