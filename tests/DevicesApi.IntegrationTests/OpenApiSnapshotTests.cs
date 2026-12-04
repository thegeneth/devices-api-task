using System.Text.Json;
using System.Text.Json.Nodes;

namespace DevicesApi.IntegrationTests;

/// <summary>
/// The committed <c>docs/openapi.json</c> is the published contract. Any change to the generated document fails
/// this test, so contract changes are always deliberate and visible in review.
/// Regenerate with: <c>UPDATE_OPENAPI_SNAPSHOT=1 dotnet test --filter OpenApiSnapshot</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public class OpenApiSnapshotTests(DevicesApiFactory factory) : ApiTestBase(factory)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Fact]
    public async Task Generated_document_matches_the_committed_contract()
    {
        var generated = JsonNode.Parse(await Client.GetStringAsync("/openapi/v1.json"))!;
        var path = Path.Combine(FindRepositoryRoot(), "docs", "openapi.json");

        if (Environment.GetEnvironmentVariable("UPDATE_OPENAPI_SNAPSHOT") == "1")
        {
            await File.WriteAllTextAsync(path, generated.ToJsonString(Indented).ReplaceLineEndings("\n") + "\n");
        }

        var committed = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
        JsonNode.DeepEquals(generated, committed).ShouldBeTrue(
            "docs/openapi.json is out of date. Review the contract change and regenerate it with " +
            "UPDATE_OPENAPI_SNAPSHOT=1 dotnet test --filter OpenApiSnapshot");
    }

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DevicesApi.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (DevicesApi.sln) not found.");
    }
}
