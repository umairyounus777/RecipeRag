using System.Net;

namespace RecipeRag.Api.Ingestion;

public sealed class RecipeSourcePolicy(IConfiguration configuration)
{
    public bool TryCanonicalize(string? sourceUrl, out Uri? canonicalUri)
    {
        canonicalUri = null;
        if (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.Port != 443
            || IPAddress.TryParse(uri.Host, out _))
            return false;

        var approvedDomains = (configuration["RecipeIngestion:ApprovedDomains"] ?? "")
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(domain => domain.Trim().TrimStart('.').ToLowerInvariant())
            .Where(domain => domain.Length > 0)
            .ToArray();
        var host = uri.Host.TrimEnd('.').ToLowerInvariant();
        if (!approvedDomains.Any(domain => host == domain || host.EndsWith($".{domain}", StringComparison.Ordinal)))
            return false;

        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !IsTrackingParameter(part.Split('=', 2)[0]))
            .ToArray();
        var builder = new UriBuilder(uri)
        {
            Host = host,
            Fragment = "",
            Query = string.Join("&", query)
        };
        if (builder.Path.Length > 1) builder.Path = builder.Path.TrimEnd('/');
        canonicalUri = builder.Uri;
        return true;
    }

    private static bool IsTrackingParameter(string name) =>
        name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
        || name.Equals("fbclid", StringComparison.OrdinalIgnoreCase)
        || name.Equals("gclid", StringComparison.OrdinalIgnoreCase);
}

public static class RecipeReviewStatus
{
    public const string Published = "Published";
    public const string NeedsReview = "NeedsReview";
    public const string Rejected = "Rejected";
}
