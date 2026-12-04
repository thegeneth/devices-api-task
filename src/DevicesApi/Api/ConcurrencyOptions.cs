namespace DevicesApi.Api;

public sealed class ConcurrencyOptions
{
    public const string SectionName = "Concurrency";

    /// <summary>When true, PUT/PATCH/DELETE without <c>If-Match</c> are rejected with 428.</summary>
    public bool RequireIfMatch { get; set; }
}
