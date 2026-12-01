using System.Globalization;
using System.Text.RegularExpressions;

namespace SignalDesk.Api.Ingestion;

public static partial class PressReleaseDate
{
    public static DateTime? Read(string url, IEnumerable<string> paragraphs)
    {
        if (!new Uri(url).AbsolutePath.Split('/').Any(s => s is "press-releases" or "press-release" or "news")) return null;
        foreach (var paragraph in paragraphs.Take(3))
        {
            var normalized = string.Join(' ', paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var match = Dateline().Match(normalized);
            if (!match.Success) match = DayFirstDateline().Match(normalized);
            if (match.Success && DateOnly.TryParseExact(match.Groups["date"].Value, ["MMMM d, yyyy", "MMMM dd, yyyy", "d MMMM yyyy", "dd MMMM yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        }
        return null;
    }

    // Only the leading place — date — dateline on a press-release page, never dates mentioned in prose.
    [GeneratedRegex(@"^\s*[\p{L} .,'’]{2,100}\s*[–—-]\s*(?<date>(?:January|February|March|April|May|June|July|August|September|October|November|December) \d{1,2}, \d{4})\s*[–—-]", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 100)]
    private static partial Regex Dateline();

    [GeneratedRegex(@"^\s*[\p{L} .'’]{2,60},\s*(?<date>\d{1,2} (?:January|February|March|April|May|June|July|August|September|October|November|December) \d{4})\s*[–—-]", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 100)]
    private static partial Regex DayFirstDateline();
}
