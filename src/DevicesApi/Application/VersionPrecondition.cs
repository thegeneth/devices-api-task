namespace DevicesApi.Application;

/// <summary>
/// The set of versions a client accepts (from <c>If-Match</c>). The operation proceeds only when the
/// current version of the resource is one of them.
/// </summary>
public sealed record VersionPrecondition(IReadOnlySet<uint> AcceptedVersions)
{
    public bool IsSatisfiedBy(uint currentVersion) => AcceptedVersions.Contains(currentVersion);
}
