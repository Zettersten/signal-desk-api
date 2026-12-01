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
        if (capturedBeforePublication) Assert.True(await service.CaptureAsync(doc, new(Html, "text/html", Page), "https://iceye.com", Ct));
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
        public Task<FetchedPage> FetchAsync(string address, string approvedUrl, CancellationToken ct)
        {
            Pages++;
            return Task.FromResult(new FetchedPage(Html, "text/html", Page));
        }
        public Task<FetchedAsset> FetchImageAsync(string address, string publisher, CancellationToken ct) =>
            Task.FromResult(new FetchedAsset(Png(256, 144), "image/png", new Uri(address)));
    }
}
