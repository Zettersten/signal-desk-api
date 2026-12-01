using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public static class SourceSchedule
{
    public static TimeSpan Interval(SourceRow source) => TimeSpan.FromMinutes(source.IntervalMinutes > 0
        ? source.IntervalMinutes : string.Equals(source.Kind, "rss", StringComparison.Ordinal) ? 60 : 360);

    public static string CanonicalUrl(Uri uri)
    {
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        var builder = new UriBuilder(uri) { Fragment = "", Query = "" };
        var retained = query.Where(p => !p.Key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) &&
            !new[] { "gclid", "fbclid", "msclkid", "trk", "_bhlid", "rcm" }.Contains(p.Key, StringComparer.OrdinalIgnoreCase))
            .SelectMany(p => p.Value.Select(value => new KeyValuePair<string, string?>(p.Key, value)));
        return Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(builder.Uri.AbsoluteUri, retained);
    }

    public static bool IsListing(Uri uri)
    {
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(s => new[] { "author", "tag", "category", "search", "events" }.Contains(s, StringComparer.OrdinalIgnoreCase)) ||
            Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query).Keys.Any(k =>
                new[] { "s", "eventDisplay", "tribe_organizer", "tribe-bar-date" }.Contains(k, StringComparer.OrdinalIgnoreCase));
    }
}
