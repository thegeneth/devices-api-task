using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DevicesApi.Infrastructure.Persistence;

/// <summary>
/// Used by the EF Core tools (<c>dotnet ef migrations add</c>, migration bundles). Keeps the tools
/// independent of the application's startup and configuration; bundles receive the real connection
/// string through <c>--connection</c>.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DevicesDb")
            ?? "Host=localhost;Database=devicesdb;Username=devices_owner";
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
    }
}
