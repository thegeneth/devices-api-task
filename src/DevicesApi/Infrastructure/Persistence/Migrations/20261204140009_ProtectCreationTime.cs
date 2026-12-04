using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevicesApi.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProtectCreationTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Defense in depth: creation_time is immutable even for writes that bypass the API.
            migrationBuilder.Sql("""
                CREATE FUNCTION devices_protect_creation_time() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.creation_time IS DISTINCT FROM OLD.creation_time THEN
                        RAISE EXCEPTION 'devices.creation_time is immutable'
                            USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NEW;
                END;
                $$;

                CREATE TRIGGER trg_devices_protect_creation_time
                    BEFORE UPDATE OF creation_time ON devices
                    FOR EACH ROW EXECUTE FUNCTION devices_protect_creation_time();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_devices_protect_creation_time ON devices;
                DROP FUNCTION IF EXISTS devices_protect_creation_time();
                """);
        }
    }
}
