using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SignalDesk.Api.AI;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;
using SignalDesk.Api.Ingestion;
using SkiaSharp;

namespace SignalDesk.Api.Tests;

public sealed class ArticleImageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Uri Page = new("https://iceye.com/news/launch");
    private const string Html = """
        <script type="application/ld+json">{"@graph":[{"@type":"Organization","logo":"/business.jpg"},{"@type":"NewsArticle","image":{"url":"../photos/launch.png","creditText":"Mission team"}}]}</script>
        <meta property="og:image" content="/og.jpg"><article><h1>Launch</h1><figure><img src="/photos/launch.png" alt="Satellite launch"><figcaption>The launch</figcaption></figure>
        <div class="related-posts"><figure><img src="/wrong.jpg"></figure></div></article>
        """;

    [Fact]
    public void Prioritizes_article_metadata_and_resolves_relative_urls()
    {
        var candidates = ArticleImageCandidates.Read(Html, Page);
        Assert.Equal(2, candidates.Length);
        Assert.Equal("https://iceye.com/photos/launch.png", candidates[0].Src);
        Assert.Equal("Satellite launch", candidates[0].Alt);
        Assert.Contains("Mission team", candidates[0].Caption);
        Assert.Contains("The launch", candidates[0].Caption);
        Assert.EndsWith("/og.jpg", candidates[1].Src);
    }

    [Fact]
    public void Site_logo_other_articles_and_related_cards_are_not_heroes()
    {
        const string html = """<meta property="og:image" content="/theme/logo-share.jpg"><script type="application/ld+json">{"@type":"Article","url":"/other","image":"/other.jpg"}</script><main><h1>Launch</h1><article><figure><img src="/card.jpg"></figure></article></main>""";
        Assert.Empty(ArticleImageCandidates.Read(html, Page));
    }

    [Fact]
    public void Resized_WordPress_figure_credit_follows_the_matching_original_only()
    {
        const string html = """<meta property="og:image" content="/wp-content/uploads/2026/launch-scaled.jpg"><article><h1>Mission</h1><figure><img src="https://i0.wp.com/iceye.com/wp-content/uploads/2026/launch-948x632.jpg?fit=948%2C632" alt="Rocket lift-off"><figcaption>Credit: launch provider</figcaption></figure></article>""";
        var image = ArticleImageCandidates.Read(html, Page)[0];
        Assert.Equal("Credit: launch provider", image.Caption);
        Assert.Equal("Rocket lift-off", image.Alt);
        var unrelated = html.Replace("i0.wp.com/iceye.com", "i0.wp.com/unrelated.com", StringComparison.Ordinal);
        Assert.Empty(ArticleImageCandidates.Read(unrelated, Page)[0].Caption);
    }

    [Theory]
    [InlineData("<main><h1>Launch</h1>", "</main>")]
    [InlineData("<main><h1>Launch</h1><article class='post-single__article'>", "</article></main>")]
    [InlineData("<main><div class='with-sidebar'><article><h1>Launch</h1>", "</article></div></main>")]
    public void Story_figures_survive_layout_classes_and_exclude_more_stories(string open, string close)
    {
        var html = $"""<body class="has-sidebar"><meta property="og:image" content="/wp-content/uploads/launch.jpg">{open}<figure class="size-newsletter"><img src="/wp-content/uploads/launch-948x632.jpg" alt="Launch"><figcaption>Credit: mission team</figcaption></figure><div class="more-stories"><figure><img src="/wrong.jpg"></figure></div>{close}</body>""";
        var candidates = ArticleImageCandidates.Read(html, Page);
        Assert.Equal("Credit: mission team", candidates[0].Caption);
        Assert.DoesNotContain(candidates, x => x.Src.EndsWith("/wrong.jpg", StringComparison.Ordinal));
    }

    [Fact]
    public void Cdn_permission_is_publisher_and_tenant_specific()
    {
        const string cdn = "https://cdn.sanity.io/images/hvd5n54p/blog/photo.jpg";
        Assert.Equal(cdn, ArticleImages.ValidateAsset(cdn, "https://planet.com").AbsoluteUri);
        Assert.Throws<ApiException>(() => ArticleImages.ValidateAsset(cdn, "https://iceye.com"));
        Assert.Throws<ApiException>(() => ArticleImages.ValidateAsset(cdn.Replace("hvd5n54p", "unrelated", StringComparison.Ordinal), "https://planet.com"));
        Assert.Throws<ApiException>(() => SafeFetcher.Validate(cdn, "https://planet.com"));
    }

    [Fact]
    public void Decoder_rejects_false_content_types_truncated_oversized_and_tracking_images()
    {
        var png = Png(256, 144);
        Assert.NotNull(ArticleImageCodec.Normalize(new(png, "image/png", Page)));
        Assert.Null(ArticleImageCodec.Normalize(new(png, "text/html", Page)));
        Assert.Null(ArticleImageCodec.Normalize(new("<html>error</html>"u8.ToArray(), "image/png", Page)));
        Assert.Null(ArticleImageCodec.Normalize(new(png[..24], "image/png", Page)));
        Assert.Null(ArticleImageCodec.Normalize(new(new byte[4_000_001], "image/jpeg", Page)));
        Assert.Null(ArticleImageCodec.Normalize(new(Png(1, 1), "image/png", Page)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Captured_and_backfilled_images_survive_publication_and_serve_jpeg(bool sector, bool capturedBeforePublication)
    {
        var fetch = new FixtureFetcher();
        using var host = new DeskFactory("live", customize: services =>
        {
            services.RemoveAll<ISourceFetcher>(); services.AddSingleton<ISourceFetcher>(fetch);
            services.RemoveAll<IArticleImageFetcher>(); services.AddSingleton<IArticleImageFetcher>(fetch);
        });
        using var client = host.CreateClient();
        host.Services.GetRequiredService<IConfiguration>()["Desk:PublicOrigin"] = "https://desk.example";
        var factory = host.Services.GetRequiredService<IDbContextFactory<DeskDb>>();
        var doc = new DocumentRow
        {
            Id = "doc-img",
            SourceId = "iceye",
            Title = "Launch",
            CanonicalUrl = Page.AbsoluteUri,
            PublishedUtc = DateTime.UtcNow.AddDays(-1),
            ParagraphsJson = Wire.Encode(new[] { new Paragraph("p1", "A launch was announced.") })
        };
        await using (var db = await factory.CreateDbContextAsync(Ct))
        {
            var source = await db.Sources.SingleAsync(x => x.Id == doc.SourceId, Ct);
            source.Approved = source.AllowArticleCapture = true;
            db.Documents.Add(doc); await db.SaveChangesAsync(Ct);
        }
        var service = host.Services.GetRequiredService<ArticleImages>();
        if (capturedBeforePublication)
            Assert.True(await service.CaptureAsync(doc, new("""<meta property="og:image" content="/photos/launch.png">""", "text/html", Page), "https://iceye.com", Ct));
        var proposal = new PublicationProposal(new("Launch", "A launch was announced.", sector ? "" : "iceye", ["p1"], []),
            new(.99, .99, "Space Infrastructure", 1, new Dictionary<string, double>(StringComparer.Ordinal) { ["iceye"] = sector ? .01 : .99 }));
        if (sector) await new SectorPublication(factory, TimeProvider.System).PublishAsync(doc.Id, proposal, Ct);
        else await host.Services.GetRequiredService<PublicationService>().PublishAsync(doc.Id, proposal, false, Ct);
        var url = "/v1/signals/" + (sector ? "sector-" : "live-") + doc.Id;
        var before = await client.GetStringAsync(url, Ct);
        var etag = (await client.GetAsync("/v1/catalog", Ct)).Headers.ETag;
        await service.BackfillAsync(Ct); await service.BackfillAsync(Ct);
        var updated = await client.GetFromJsonAsync<Signal>(url, Wire.Json, Ct);
        Assert.Equal("https://desk.example/media/articles/doc-img.jpg", updated!.Image!.Src);
        Assert.Equal(Wire.Encode(Wire.Decode<Signal>(before) with { Image = null }), Wire.Encode(updated with { Image = null }));
        Assert.Equal(capturedBeforePublication ? 0 : 1, fetch.Pages);
        if (!sector && !capturedBeforePublication) Assert.NotEqual(etag, (await client.GetAsync("/v1/catalog", Ct)).Headers.ETag);
        var media = await client.GetAsync(new Uri(updated.Image.Src).AbsolutePath, Ct);
        Assert.Equal(HttpStatusCode.OK, media.StatusCode);
        Assert.Equal("image/jpeg", media.Content.Headers.ContentType!.MediaType);
        using var decoded = SKBitmap.Decode(await media.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(256, decoded.Width);
        if (capturedBeforePublication)
            await VerifyTextRefreshAsync(host, client, fetch, updated);
    }

    private static async Task VerifyTextRefreshAsync(DeskFactory host, HttpClient client, FixtureFetcher fetch, Signal updated)
    {
        var service = host.Services.GetRequiredService<ArticleImages>();
        var url = "/v1/signals/" + updated.Id;
        Assert.Empty(updated.Image!.Caption);
        var bytes = await client.GetByteArrayAsync(new Uri(updated.Image.Src).AbsolutePath, Ct);
        var imageFetches = fetch.Images;
        await service.BackfillAsync(Ct, refreshText: true);
        var refreshed = await client.GetFromJsonAsync<Signal>(url, Wire.Json, Ct);
        Assert.Equal("Satellite launch", refreshed!.Image!.Alt);
        Assert.Equal("The launch · Mission team", refreshed.Image.Caption);
        Assert.Equal(updated.Image.Src, refreshed.Image.Src);
        Assert.Equal(Wire.Encode(updated with { Image = null }), Wire.Encode(refreshed with { Image = null }));
        await service.BackfillAsync(Ct, refreshText: true);
        Assert.Equal(Wire.Encode(refreshed), Wire.Encode(await client.GetFromJsonAsync<Signal>(url, Wire.Json, Ct)));
        Assert.Equal(bytes, await client.GetByteArrayAsync(new Uri(refreshed.Image.Src).AbsolutePath, Ct));
        Assert.Equal(imageFetches, fetch.Images);
        await using var db = await host.Services.GetRequiredService<IDbContextFactory<DeskDb>>().CreateDbContextAsync(Ct);
        Assert.Equal(refreshed.Image, await ArticleImages.StoredAsync(db, "doc-img", Ct));
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
        return bytes.ToArray();
    }

    private sealed class FixtureFetcher : ISourceFetcher, IArticleImageFetcher
    {
        public int Pages { get; private set; }
        public int Images { get; private set; }
        public Task<FetchedPage> FetchAsync(string address, string approvedUrl, CancellationToken ct)
        {
            Pages++;
            return Task.FromResult(new FetchedPage(Html, "text/html", Page));
        }
        public Task<FetchedAsset> FetchImageAsync(string address, string publisher, CancellationToken ct)
        {
            Images++;
            return Task.FromResult(new FetchedAsset(Png(256, 144), "image/png", new Uri(address)));
        }
    }
}
