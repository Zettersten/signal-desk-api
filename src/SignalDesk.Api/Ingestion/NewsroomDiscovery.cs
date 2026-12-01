using AngleSharp.Html.Parser;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;

namespace SignalDesk.Api.Ingestion;

public static class NewsroomDiscovery
{
    public static SearchHit[] Parse(string html, string newsroomUrl, string publisherUrl)
    {
        var page = new HtmlParser().ParseDocument(html);
        foreach (var node in page.QuerySelectorAll("nav,header,footer,aside,script,style")) node.Remove();
        var root = page.QuerySelector("main") ?? page.Body;
        if (root is null) return [];
        var hits = new List<SearchHit>();
        foreach (var link in root.QuerySelectorAll("a[href]"))
        {
            if (!Uri.TryCreate(new Uri(newsroomUrl), link.GetAttribute("href"), out var uri)) continue;
            try { SafeFetcher.Validate(uri.AbsoluteUri, publisherUrl); }
            catch (ApiException) { continue; }
            if (SourceSchedule.IsListing(uri) || string.Equals(uri.AbsolutePath.TrimEnd('/'), new Uri(newsroomUrl).AbsolutePath.TrimEnd('/'), StringComparison.Ordinal)) continue;
            var title = link.QuerySelector("h2,h3,h4")?.TextContent ?? link.GetAttribute("aria-label") ?? link.TextContent;
            title = string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (title.Length < 25 || title.Length > 500 || !uri.AbsolutePath.Split('/').Any(s => s is "news" or "newsroom" or "press-releases" or "press-release" or "updates" or "blog" or "pulse" or "news-insights" or "news-archive")) continue;
            hits.Add(new(title, SourceSchedule.CanonicalUrl(uri), "", null));
        }
        // Discovery dates are deliberately unknown; article publication metadata supplies the date.
        return hits.DistinctBy(x => x.Url, StringComparer.Ordinal).Take(50).ToArray();
    }
}
