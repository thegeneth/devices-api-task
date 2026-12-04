using DevicesApi.Application;
using DevicesApi.Application.Exceptions;
using DevicesApi.Domain;
using DevicesApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DevicesApi.IntegrationTests;

/// <summary>Guarantees that hold at the database level, independently of the API.</summary>
[Collection(ApiTestGroup.Name)]
public class DatabaseTests(DevicesApiFactory factory)
{
    private async Task<Guid> SeedAsync(DeviceState state = DeviceState.Available)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
        var device = Device.Create("Seed", $"brand-{Guid.NewGuid():N}", state, DateTimeOffset.UtcNow);
        repository.Add(device);
        await repository.SaveChangesAsync(CancellationToken.None);
        return device.Id;
    }

    private async Task ExecuteSqlAsync(string sql, Guid id)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Creation_time_cannot_be_changed_with_raw_sql()
    {
        var id = await SeedAsync();

        var ex = await Should.ThrowAsync<PostgresException>(() =>
            ExecuteSqlAsync("UPDATE devices SET creation_time = now() - interval '1 year' WHERE id = @id", id));

        ex.MessageText.ShouldContain("immutable");
    }

    [Fact]
    public async Task Other_columns_remain_updatable_with_raw_sql()
    {
        var id = await SeedAsync();

        await Should.NotThrowAsync(() => ExecuteSqlAsync("UPDATE devices SET name = 'Changed' WHERE id = @id", id));
    }

    [Fact]
    public async Task Invalid_state_is_rejected_by_check_constraint()
    {
        var id = await SeedAsync();

        var ex = await Should.ThrowAsync<PostgresException>(() =>
            ExecuteSqlAsync("UPDATE devices SET state = 'InUse' WHERE id = @id", id));

        ex.ConstraintName.ShouldBe("ck_devices_state");
    }

    [Fact]
    public async Task Invalid_history_state_is_rejected_by_check_constraint()
    {
        var id = await SeedAsync();

        var ex = await Should.ThrowAsync<PostgresException>(() =>
            ExecuteSqlAsync(
                "INSERT INTO device_state_history (device_id, from_state, to_state, changed_at) VALUES (@id, NULL, 'broken', now())",
                id));

        ex.ConstraintName.ShouldBe("ck_device_state_history_to_state");
    }

    [Fact]
    public async Task Creation_time_cannot_be_modified_through_ef()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var device = Device.Create("Immutable", $"brand-{Guid.NewGuid():N}", DeviceState.Available, DateTimeOffset.UtcNow);
        db.Devices.Add(device);
        await db.SaveChangesAsync();

        db.Entry(device).Property(d => d.CreationTime).CurrentValue = DateTimeOffset.UnixEpoch;

        await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Concurrent_updates_of_the_same_device_are_detected()
    {
        var id = await SeedAsync();

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var repoA = scopeA.ServiceProvider.GetRequiredService<IDeviceRepository>();
        var repoB = scopeB.ServiceProvider.GetRequiredService<IDeviceRepository>();
        var copyA = (await repoA.GetForUpdateAsync(id, CancellationToken.None))!;
        var copyB = (await repoB.GetForUpdateAsync(id, CancellationToken.None))!;

        copyA.Update(copyA.Name, copyA.Brand, DeviceState.InUse, DateTimeOffset.UtcNow);
        await repoA.SaveChangesAsync(CancellationToken.None);

        // B still believes the device is available and renames it: it must not silently win.
        copyB.Update("Renamed", copyB.Brand, DeviceState.Available, DateTimeOffset.UtcNow);
        await Should.ThrowAsync<ConcurrencyConflictException>(() => repoB.SaveChangesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task State_history_is_kept_after_the_device_is_deleted()
    {
        var id = await SeedAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
            repository.Remove((await repository.GetForUpdateAsync(id, CancellationToken.None))!);
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var verify = factory.Services.CreateAsyncScope();
        var history = await verify.ServiceProvider.GetRequiredService<IDeviceRepository>()
            .GetStateHistoryAsync(id, CancellationToken.None);
        history.ShouldHaveSingleItem().ToState.ShouldBe(DeviceState.Available);
    }

    [Fact]
    public async Task All_migrations_can_be_rolled_back_and_reapplied()
    {
        var connectionString = await factory.CreateEmptyDatabaseAsync();
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
            await using var db = new AppDbContext(options);
            var migrator = db.GetService<IMigrator>();

            await migrator.MigrateAsync();
            await migrator.MigrateAsync(Migration.InitialDatabase);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBeEmpty();

            await migrator.MigrateAsync();
            (await db.Database.GetPendingMigrationsAsync()).ShouldBeEmpty();
        }
        finally
        {
            await factory.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task Legacy_rows_are_converted_by_the_data_migrations()
    {
        var connectionString = await factory.CreateEmptyDatabaseAsync();
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
            await using var db = new AppDbContext(options);
            var migrator = db.GetService<IMigrator>();
            var migrations = db.Database.GetMigrations().ToList();

            // A row written by the first released schema (enum names, no updated_at, no history).
            await migrator.MigrateAsync(migrations[0]);
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO devices (id, name, brand, state, creation_time) VALUES ({id}, 'Old', 'Legacy', 'InUse', {DateTimeOffset.UnixEpoch})");

            await migrator.MigrateAsync();

            var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == id);
            device.State.ShouldBe(DeviceState.InUse);
            device.UpdatedAt.ShouldBe(DateTimeOffset.UnixEpoch);
            (await db.Set<DeviceStateHistoryEntry>().CountAsync(h => h.DeviceId == id)).ShouldBe(1);
        }
        finally
        {
            await factory.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task Count_by_state_returns_all_states_with_accurate_counts()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
        var before = await repository.CountByStateAsync(CancellationToken.None);

        await SeedAsync(DeviceState.Available);
        await SeedAsync(DeviceState.InUse);
        await SeedAsync(DeviceState.Inactive);

        var after = await repository.CountByStateAsync(CancellationToken.None);

        after.Keys.ShouldBe([DeviceState.Available, DeviceState.InUse, DeviceState.Inactive], ignoreOrder: true);
        after[DeviceState.Available].ShouldBe(before[DeviceState.Available] + 1);
        after[DeviceState.InUse].ShouldBe(before[DeviceState.InUse] + 1);
        after[DeviceState.Inactive].ShouldBe(before[DeviceState.Inactive] + 1);
    }

    [Fact]
    public async Task Brand_filter_uses_case_insensitive_btree_index()
    {
        var connectionString = await factory.CreateEmptyDatabaseAsync();
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
            await using var db = new AppDbContext(options);
            await db.Database.MigrateAsync();

            // Seed enough rows across distinct brands so the PostgreSQL planner prefers an index scan over a seq scan.
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO devices (id, name, brand, state, creation_time, updated_at)
                SELECT gen_random_uuid(), 'Device ' || g, 'Brand-' || (g % 200), 'available', now(), now()
                FROM generate_series(1, 2000) AS g;
                ANALYZE devices;
                """);

            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "EXPLAIN (ANALYZE, FORMAT TEXT) SELECT id, name, brand FROM devices WHERE brand = 'brand-42'",
                connection);
            var lines = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                lines.Add(reader.GetString(0));
            }

            var plan = string.Join('\n', lines);
            plan.ShouldContain("ix_devices_brand");
        }
        finally
        {
            await factory.DropDatabaseAsync(connectionString);
        }
    }
}
