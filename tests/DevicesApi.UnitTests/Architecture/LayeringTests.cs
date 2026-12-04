using DevicesApi.Domain;
using NetArchTest.Rules;

namespace DevicesApi.UnitTests.Architecture;

/// <summary>
/// The service is one deployable organized in layers; these rules keep dependencies pointing inwards
/// (Api -> Application -> Domain, Infrastructure -> Application/Domain) so the boundaries survive refactoring.
/// </summary>
public class LayeringTests
{
    private const string Domain = "DevicesApi.Domain";
    private const string Application = "DevicesApi.Application";
    private const string Infrastructure = "DevicesApi.Infrastructure";
    private const string Api = "DevicesApi.Api";

    private static Types AllTypes => Types.InAssembly(typeof(Device).Assembly);

    [Fact]
    public void Domain_depends_on_nothing_but_the_base_library()
    {
        var result = AllTypes.That().ResideInNamespace(Domain)
            .ShouldNot().HaveDependencyOnAny(
                Application, Infrastructure, Api,
                "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Microsoft.Extensions",
                "Microsoft.OpenApi", "Microsoft.Net.Http", "Npgsql", "FluentValidation",
                "OpenTelemetry", "Scalar", "System.Text.Json", "System.Net.Http")
            .GetResult();

        result.ShouldSatisfy();
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_http_endpoints()
    {
        var result = AllTypes.That().ResideInNamespace(Application)
            .ShouldNot().HaveDependencyOnAny(
                Infrastructure, Api, "Microsoft.EntityFrameworkCore", "Npgsql",
                "OpenTelemetry", "Scalar", "Microsoft.OpenApi")
            .GetResult();

        result.ShouldSatisfy();

        // Only the query-string binding DTO uses [FromQuery]; services and domain use cases stay ASP.NET-free.
        var aspNetLeak = AllTypes.That().ResideInNamespace(Application)
            .And().DoNotHaveName("DeviceListRequest")
            .ShouldNot().HaveDependencyOn("Microsoft.AspNetCore")
            .GetResult();

        aspNetLeak.ShouldSatisfy();
    }

    [Fact]
    public void Api_does_not_reach_into_persistence()
    {
        var result = AllTypes.That().ResideInNamespace(Api)
            .ShouldNot().HaveDependencyOnAny(Infrastructure, "Microsoft.EntityFrameworkCore", "Npgsql.NpgsqlConnection")
            .GetResult();

        result.ShouldSatisfy();
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_http_layer()
    {
        var result = AllTypes.That().ResideInNamespace(Infrastructure)
            .ShouldNot().HaveDependencyOn(Api)
            .GetResult();

        result.ShouldSatisfy();
    }

    [Fact]
    public void Domain_and_application_services_are_sealed_or_static()
    {
        var result = AllTypes.That().ResideInNamespaceMatching(@"^DevicesApi\.(Domain|Application)(\.|$)")
            .And().AreClasses().And().AreNotAbstract()
            .Should().BeSealed()
            .GetResult();

        result.ShouldSatisfy();
    }
}

internal static class ArchitectureAssertions
{
    public static void ShouldSatisfy(this TestResult result) =>
        result.IsSuccessful.ShouldBeTrue(
            "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []));
}
