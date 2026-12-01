using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Ingestion;

public static partial class ArticleImageCandidates
{
    private static readonly string[] Generic = ["logo", "favicon", "placeholder", "default-image", "default-social", "pixel.gif", "tracking", "avatar", "advertisement", "sponsor-banner", "social-default", "default-og", "og-default"];
    private static readonly string[] Unrelated = ["related", "recommended", "sponsor", "advert", "promo", "newsletter", "sidebar", "author-bio", "more-stories", "curated-content", "post-card"];

    public static SignalImage[] Read(string html, Uri article)
    {
        var page = new HtmlParser().ParseDocument(html);
        var candidates = new List<SignalImage>();
        var figures = Figures(page, article).ToArray();
        foreach (var script in page.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using var json = JsonDocument.Parse(script.TextContent, new() { MaxDepth = 32 });
                candidates.AddRange(Structured(json.RootElement, article, page.QuerySelector("link[rel='canonical']")?.GetAttribute("href")));
            }
            catch (JsonException) { }
        }
        var og = page.QuerySelector("meta[property='og:image'],meta[name='og:image']")?.GetAttribute("content");
        if (Candidate(article, og, page.QuerySelector("meta[property='og:image:alt']")?.GetAttribute("content"), null) is { } social &&
            !string.Equals(page.QuerySelector("meta[property='og:type']")?.GetAttribute("content"), "website", StringComparison.OrdinalIgnoreCase))
            candidates.Add(social);
        candidates.AddRange(figures);
        return candidates.DistinctBy(x => x.Src, StringComparer.Ordinal).Take(3).Select(x =>
        {
            var figure = figures.FirstOrDefault(f => SameImage(f.Src, x.Src));
            var captions = new[] { figure?.Caption, x.Caption }.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal);
            return x with { Alt = x.Alt.Length > 0 ? x.Alt : figure?.Alt ?? "", Caption = Clean(string.Join(" · ", captions)) };
        }).ToArray();
    }

    internal static bool SameImage(string left, string right) => string.Equals(left, right, StringComparison.Ordinal) ||
        WordPressOriginal(left) is { } original && string.Equals(original, WordPressOriginal(right), StringComparison.Ordinal);

    private static string? WordPressOriginal(string address)
    {
        var uri = new Uri(address);
        // WordPress Photon embeds the original host in the path; transformation queries resize the same upload.
        var path = string.Equals(uri.Host, "i0.wp.com", StringComparison.Ordinal) ? uri.AbsolutePath.TrimStart('/') : uri.Host + uri.AbsolutePath;
        return path.Contains("/wp-content/uploads/", StringComparison.Ordinal) ? ThumbnailSuffix().Replace(path, "") : null;
    }

    [GeneratedRegex(@"-(?:scaled|\d{1,5}x\d{1,5})(?=\.(?:jpe?g|png|webp)$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex ThumbnailSuffix();

    private static IEnumerable<SignalImage> Figures(IDocument page, Uri article)
    {
        var heading = page.QuerySelector("main h1,article h1,h1");
        var root = heading?.Closest("article") ?? page.QuerySelector("main article[itemprop='articleBody'],main article.post-single__article") ?? page.QuerySelector("main") ?? page.QuerySelector("article");
        if (root is null) yield break;
        foreach (var img in root.QuerySelectorAll("figure img, img[itemprop='image'], .post-thumbnail img, .hero img, .featured-image img"))
        {
            if (img.Closest("aside,nav,footer,[role='complementary']") is not null || img.Closest("article") is { } enclosing && enclosing != root) continue;
            if (img.Ancestors().OfType<IElement>().TakeWhile(a => a != root).Any(a =>
                (a.ClassName + " " + a.Id).Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(token =>
                    Unrelated.Any(word => string.Equals(token, word, StringComparison.OrdinalIgnoreCase) || token.StartsWith(word + "-", StringComparison.OrdinalIgnoreCase))))) continue;
            var figure = img.Closest("figure");
            var caption = figure?.QuerySelector("figcaption")?.TextContent;
            if (Candidate(article, img.GetAttribute("data-src") ?? img.GetAttribute("src"), img.GetAttribute("alt"), caption) is { } image)
                yield return image;
        }
    }

    private static IEnumerable<SignalImage> Structured(JsonElement node, Uri article, string? canonical)
    {
        if (node.ValueKind == JsonValueKind.Array)
            return node.EnumerateArray().SelectMany(x => Structured(x, article, canonical));
        if (node.ValueKind != JsonValueKind.Object) return [];
        if (node.TryGetProperty("@graph", out var graph)) return Structured(graph, article, canonical);
        if (!node.TryGetProperty("@type", out var type) || !Types(type).Any(t => t is "Article" or "NewsArticle" or "BlogPosting" or "ReportageNewsArticle")) return [];
        if (String(node, "url") is { } url && Uri.TryCreate(article, url, out var owner) &&
            !string.Equals(owner.GetLeftPart(UriPartial.Path).TrimEnd('/'), article.GetLeftPart(UriPartial.Path).TrimEnd('/'), StringComparison.Ordinal) &&
            !string.Equals(owner.AbsoluteUri.TrimEnd('/'), canonical?.TrimEnd('/'), StringComparison.Ordinal)) return [];
        return node.TryGetProperty("image", out var images) ? Images(images, article) : [];
    }

    private static IEnumerable<string?> Types(JsonElement type) => type.ValueKind == JsonValueKind.Array ?
        type.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()) :
        type.ValueKind == JsonValueKind.String ? [type.GetString()] : [];

    private static IEnumerable<SignalImage> Images(JsonElement node, Uri article)
    {
        if (node.ValueKind == JsonValueKind.Array) return node.EnumerateArray().SelectMany(x => Images(x, article));
        var url = node.ValueKind == JsonValueKind.String ? node.GetString() : String(node, "contentUrl") ?? String(node, "url");
        var credit = String(node, "creditText") ?? String(node, "copyrightNotice");
        var caption = string.Join(" · ", new[] { String(node, "caption"), credit }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal));
        return Candidate(article, url, String(node, "description"), caption) is { } result ? [result] : [];
    }

    private static string? String(JsonElement node, string key) => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static SignalImage? Candidate(Uri article, string? src, string? alt, string? caption)
    {
        if (string.IsNullOrWhiteSpace(src) || src.Length > 4096 || !Uri.TryCreate(article, src, out var uri) || !string.Equals(uri.Scheme, "https", StringComparison.Ordinal) ||
            Generic.Any(word => (Uri.UnescapeDataString(uri.AbsolutePath) + " " + alt).Contains(word, StringComparison.OrdinalIgnoreCase)) ||
            uri.AbsolutePath.Contains("/themes/", StringComparison.OrdinalIgnoreCase)) return null;
        return new(uri.AbsoluteUri, Clean(alt), Clean(caption));
    }

    private static string Clean(string? text)
    {
        var normalized = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return normalized[..Math.Min(normalized.Length, 2000)];
    }
}
