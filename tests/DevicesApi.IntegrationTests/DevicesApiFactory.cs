using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;

namespace DevicesApi.IntegrationTests;

/// <summary>
/// Boots the real API against a real PostgreSQL database.
/// By default a disposable PostgreSQL container is started with Testcontainers (requires Docker).
/// Set <c>DEVICES_TEST_CONNECTION_STRING</c> to use an existing server instead; a throw-away
/// database is created on it and dropped at the end of the run.
/// </summary>
public sealed class DevicesApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string ExternalConnectionStringVariable = "DEVICES_TEST_CONNECTION_STRING";

    public static readonly JsonSerializerOptions Json = CreateJsonOptions();

    private PostgreSqlContainer? _container;
    private string? _externalDatabase;
    private string? _externalAdminConnectionString;
    private string _connectionString = string.Empty;

    public string ConnectionString => _connectionString;

    /// <summary>Connection string for a brand-new, empty database on the same server (caller drops it).</summary>
    public async Task<string> CreateEmptyDatabaseAsync()
    {
        var name = $"devices_scratch_{Guid.NewGuid():N}";
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection))
        {
            await command.ExecuteNonQueryAsync();
        }

        return new NpgsqlConnectionStringBuilder(_connectionString) { Database = name }.ConnectionString;
    }

    public async Task DropDatabaseAsync(string connectionString)
    {
        var name = new NpgsqlConnectionStringBuilder(connectionString).Database;
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection);
        await command.ExecuteNonQueryAsync();
    }

    private string AdminConnectionString =>
        _externalAdminConnectionString
        ?? new NpgsqlConnectionStringBuilder(_connectionString) { Database = "postgres" }.ConnectionString;

    public async Task InitializeAsync()
    {
        var external = Environment.GetEnvironmentVariable(ExternalConnectionStringVariable);
        if (!string.IsNullOrWhiteSpace(external))
        {
            // Always administer through the maintenance database, whatever database the variable names.
            _externalAdminConnectionString = new NpgsqlConnectionStringBuilder(external) { Database = "postgres" }.ConnectionString;
            _externalDatabase = $"devices_it_{Guid.NewGuid():N}";
            _connectionString = new NpgsqlConnectionStringBuilder(external) { Database = _externalDatabase }.ConnectionString;
            return;
        }

        _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await _container.StartAsync();
        _connectionString = _container.GetConnectionString();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DevicesDb", _connectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("OpenApi:Enabled", "true");
        // The in-memory test server has no client IP: every test would share one rate-limit bucket.
        builder.UseSetting("Traffic:RateLimitPermits", "0");
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }

        if (_externalDatabase is not null)
        {
            NpgsqlConnection.ClearAllPools();
            await using var connection = new NpgsqlConnection(_externalAdminConnectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_externalDatabase}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false));
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip;
        return options;
    }
}

[CollectionDefinition(Name)]
public sealed class ApiTestGroup : ICollectionFixture<DevicesApiFactory>
{
    public const string Name = "api";
}

public static class HttpExtensions
{
    public static Task<T?> ReadAsAsync<T>(this HttpContent content) =>
        content.ReadFromJsonAsync<T>(DevicesApiFactory.Json);

    public static Task<HttpResponseMessage> PostJsonAsync<T>(this HttpClient client, string url, T body) =>
        client.PostAsJsonAsync(url, body, DevicesApiFactory.Json);

    public static Task<HttpResponseMessage> PutJsonAsync<T>(this HttpClient client, string url, T body) =>
        client.PutAsJsonAsync(url, body, DevicesApiFactory.Json);

    public static Task<HttpResponseMessage> PatchJsonAsync<T>(this HttpClient client, string url, T body) =>
        client.PatchAsJsonAsync(url, body, DevicesApiFactory.Json);
}
