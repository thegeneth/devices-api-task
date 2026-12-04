using DevicesApi.Application;
using Microsoft.Net.Http.Headers;

namespace DevicesApi.Api.Http;

/// <summary>Maps resource versions to strong entity tags and parses conditional request headers.</summary>
internal static class ETags
{
    public static string Format(uint version) => $"\"{version}\"";

    public static void Set(HttpResponse response, uint version) => response.Headers.ETag = Format(version);

    /// <summary>
    /// Parses <c>If-Match</c>. Returns <c>null</c> when the header is absent or <c>*</c> (no version check).
    /// Weak tags never satisfy <c>If-Match</c> (RFC 9110 strong comparison), so they are dropped.
    /// </summary>
    public static bool TryParseIfMatch(string? header, out VersionPrecondition? precondition)
    {
        precondition = null;
        if (header is null)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(header))
        {
            return false;
        }

        if (!EntityTagHeaderValue.TryParseList([header], out var tags) || tags.Count == 0)
        {
            return false;
        }

        if (tags.Any(t => t.Equals(EntityTagHeaderValue.Any)))
        {
            // RFC 9110 §13.1.1: '*' cannot be combined with entity tags.
            return tags.Count == 1;
        }

        var versions = new HashSet<uint>();
        foreach (var tag in tags.Where(t => !t.IsWeak))
        {
            if (uint.TryParse(tag.Tag.AsSpan().Trim('"'), out var version))
            {
                versions.Add(version);
            }
        }

        precondition = new VersionPrecondition(versions);
        return true;
    }

    /// <summary><c>If-None-Match</c> uses weak comparison: <c>W/"5"</c> matches version 5.</summary>
    public static bool IfNoneMatchHits(string? header, uint currentVersion)
    {
        if (string.IsNullOrWhiteSpace(header) || !EntityTagHeaderValue.TryParseList([header], out var tags))
        {
            return false;
        }

        var current = new EntityTagHeaderValue(Format(currentVersion));
        return tags.Any(t => t.Equals(EntityTagHeaderValue.Any) || t.Compare(current, useStrongComparison: false));
    }
}
