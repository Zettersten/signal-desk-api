using System.Globalization;
using System.Text.Json;
using AngleSharp.Dom;

namespace SignalDesk.Api.Ingestion;

public static class ArticlePublicationDate
{
    public static (DateTime? Date, string Precision) Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return (null, "unknown");
        if (DateOnly.TryParseExact(value.Trim(), ["yyyy-MM-dd", "MMM d, yyyy", "MMM dd, yyyy", "MMMM d, yyyy", "MMMM dd, yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return (day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), "day");
        // A time without a timezone is ambiguous. Retain its explicit calendar date instead.
        var timezone = value.EndsWith('Z') || value.EndsWith("GMT", StringComparison.OrdinalIgnoreCase) ||
            value.Contains('+') || (value.Length > 19 && value[19..].Contains('-'));
        if (timezone && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
            return (instant.UtcDateTime, "instant");
        if (value.Length >= 10 && DateOnly.TryParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
            return (day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), "day");
        return (null, "unknown");
    }

    public static (DateTime? Date, string Precision) Read(IDocument page)
    {
        foreach (var selector in new[] { "meta[property='article:published_time']", "meta[name='govuk:first-published-at']",
            "meta[itemprop='datePublished']", "meta[name='date']" })
        {
            var result = Parse(page.QuerySelector(selector)?.GetAttribute("content"));
            if (result.Date is not null) return result;
        }
        foreach (var script in page.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using var json = JsonDocument.Parse(script.TextContent, new() { MaxDepth = 32 });
                var result = ReadJson(json.RootElement);
                if (result.Date is not null) return result;
            }
            catch (JsonException) { }
        }
        return Parse(page.QuerySelector("article time[datetime], main time[datetime], time[itemprop='datePublished']")?.GetAttribute("datetime"));
    }

    private static (DateTime? Date, string Precision) ReadJson(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("datePublished", out var published) && published.ValueKind == JsonValueKind.String)
            {
                var date = Parse(published.GetString());
                if (date.Date is not null) return date;
            }
            if (element.TryGetProperty("@graph", out var graph)) return ReadJson(graph);
        }
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
            {
                var date = ReadJson(item);
                if (date.Date is not null) return date;
            }
        return (null, "unknown");
    }
}
