using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Configuration;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Ingestion;

public sealed class ArticleImages(IDbContextFactory<DeskDb> factory, IConfiguration configuration, ISourceFetcher fetcher,
    IArticleImageFetcher imageFetcher, ILogger<ArticleImages> logger)
{
    // Only these publisher/CDN tenant pairs extend the ordinary publisher host policy. Recheck every redirect.
    public static Uri ValidateAsset(string address, string publisher)
    {
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Port == 443 && string.Equals(uri.Scheme, "https", StringComparison.Ordinal) && uri.UserInfo.Length == 0)
        {
            var allowed = (SafeFetcher.Host(publisher), uri.IdnHost) switch
            {
                ("gov.uk", "assets.publishing.service.gov.uk") => uri.AbsolutePath.StartsWith("/media/", StringComparison.Ordinal),
                ("planet.com", "cdn.sanity.io") => uri.AbsolutePath.StartsWith("/images/hvd5n54p/", StringComparison.Ordinal),
                ("spacenews.com", "i0.wp.com") => uri.AbsolutePath.StartsWith("/spacenews.com/", StringComparison.Ordinal),
                _ => false
            };
            if (allowed) return uri;
        }
        return SafeFetcher.Validate(address, publisher);
    }

    public static async Task<SignalImage?> StoredAsync(DeskDb db, string documentId, CancellationToken ct)
    {
        var json = await db.ArticleImages.Where(x => x.DocumentId == documentId).Select(x => x.ImageJson).SingleOrDefaultAsync(ct);
        return json is null ? null : Wire.Decode<SignalImage>(json);
    }

    public async Task<bool> CaptureAsync(DocumentRow document, FetchedPage page, string publisher, CancellationToken ct)
    {
        try { return await CaptureCandidatesAsync(document, page, publisher, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Optional image capture failed for {Document}: {Reason}", document.Id, e.GetType().Name);
            return false;
        }
    }

    private async Task<bool> CaptureCandidatesAsync(DocumentRow document, FetchedPage page, string publisher, CancellationToken ct)
    {
        var host = configuration["WEBSITE_HOSTNAME"];
        var origin = configuration["Desk:PublicOrigin"] ?? (host is null ? null : "https://" + host);
        if (origin is null) return false;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var api) || !string.Equals(api.Scheme, "https", StringComparison.Ordinal) || api.UserInfo.Length > 0)
            throw new InvalidOperationException("Desk:PublicOrigin must be an absolute HTTPS API origin.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        foreach (var candidate in ArticleImageCandidates.Read(page.Text, page.FinalUri ?? new Uri(document.CanonicalUrl)))
        {
            try
            {
                var fetched = await imageFetcher.FetchImageAsync(candidate.Src, publisher, deadline.Token);
                var jpeg = ArticleImageCodec.Normalize(fetched);
                if (jpeg is null) continue;
                var image = candidate with
                {
                    Src = new Uri(api, $"/media/articles/{document.Id}.jpg").AbsoluteUri,
                    Alt = candidate.Alt.Length > 0 ? candidate.Alt : $"Article image: {document.Title}"
                };
                return await SaveAsync(document.Id, image, fetched.FinalUri.AbsoluteUri, jpeg, ct);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { break; }
            catch (Exception e) when (e is ApiException or HttpRequestException or IOException or ArgumentException or InvalidDataException)
            { logger.LogDebug("Image unavailable for {Document}: {Reason}", document.Id, e.GetType().Name); }
        }
        return false;
    }

    private async Task<bool> SaveAsync(string id, SignalImage image, string sourceUrl, byte[] jpeg, CancellationToken ct)
    {
        return await DatabaseTransaction.RunAsync(factory, "publication", async (db, token) =>
        {
            if (await db.ArticleImages.AnyAsync(x => x.DocumentId == id, token)) return false;
            var company = await db.Signals.SingleOrDefaultAsync(x => x.DocumentId == id, token);
            var sector = await db.SectorSignals.SingleOrDefaultAsync(x => x.DocumentId == id, token);
            if (company is not null && Wire.Decode<Signal>(company.PayloadJson).Image is not null ||
                sector is not null && Wire.Decode<Signal>(sector.PayloadJson).Image is not null) return false;
            db.ArticleImages.Add(new() { DocumentId = id, ImageJson = Wire.Encode(image), SourceUrl = sourceUrl, Jpeg = jpeg });
            if (company is not null) company.PayloadJson = Attach(company.PayloadJson, image);
            if (sector is not null) sector.PayloadJson = Attach(sector.PayloadJson, image);
            await db.SaveChangesAsync(token);
            return true;
        }, ct);
    }

    private static string Attach(string json, SignalImage image)
    {
        var payload = JsonNode.Parse(json)!.AsObject();
        payload["image"] = JsonNode.Parse(Wire.Encode(image));
        return payload.ToJsonString(Wire.Json);
    }

    private async Task<bool> FillMissingTextAsync(DocumentRow doc, FetchedPage page, CancellationToken ct)
    {
        var candidates = ArticleImageCandidates.Read(page.Text, page.FinalUri ?? new Uri(doc.CanonicalUrl));
        return await DatabaseTransaction.RunAsync(factory, "publication", async (db, token) =>
        {
            var stored = await db.ArticleImages.Where(x => x.DocumentId == doc.Id).Select(x => new { x.SourceUrl, x.ImageJson }).SingleAsync(token);
            var candidate = candidates.FirstOrDefault(x => ArticleImageCandidates.SameImage(x.Src, stored.SourceUrl));
            if (candidate is null) return false;
            var old = Wire.Decode<SignalImage>(stored.ImageJson);
            var image = old with
            {
                Caption = old.Caption.Length == 0 ? candidate.Caption : old.Caption,
                Alt = string.Equals(old.Alt, $"Article image: {doc.Title}", StringComparison.Ordinal) && candidate.Alt.Length > 0 ? candidate.Alt : old.Alt
            };
            if (image == old) return false;
            var json = Wire.Encode(image);
            await db.ArticleImages.Where(x => x.DocumentId == doc.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ImageJson, json), token);
            var company = await db.Signals.SingleOrDefaultAsync(x => x.DocumentId == doc.Id, token);
            var sector = await db.SectorSignals.SingleOrDefaultAsync(x => x.DocumentId == doc.Id, token);
            if (company is not null) company.PayloadJson = Attach(company.PayloadJson, image);
            if (sector is not null) sector.PayloadJson = Attach(sector.PayloadJson, image);
            await db.SaveChangesAsync(token);
            return true;
        }, ct);
    }

    public async Task BackfillAsync(CancellationToken ct, bool refreshText = false)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = await db.Documents.AsNoTracking()
            .Where(x => x.Source.Approved && x.Source.AllowArticleCapture && db.ArticleImages.Any(i => i.DocumentId == x.Id) == refreshText &&
                (db.Signals.Any(s => s.DocumentId == x.Id) || db.SectorSignals.Any(s => s.DocumentId == x.Id)))
            .OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(ct);
        var added = 0;
        foreach (var id in ids)
        {
            var doc = await db.Documents.AsNoTracking().Include(x => x.Source).ThenInclude(x => x.Publisher)
                .FirstOrDefaultAsync(x => x.Id == id && x.Source.Approved && x.Source.AllowArticleCapture, ct);
            if (doc is null) continue;
            try
            {
                var page = await fetcher.FetchAsync(doc.CanonicalUrl, doc.Source.Publisher.Website, ct);
                if (refreshText ? await FillMissingTextAsync(doc, page, ct) : await CaptureAsync(doc, page, doc.Source.Publisher.Website, ct)) added++;
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is ApiException or HttpRequestException or IOException or OperationCanceledException)
            { logger.LogInformation("Skipped article image for {Document}: {Reason}", doc.Id, e.GetType().Name); }
        }
        Console.WriteLine($"Hero image {(refreshText ? "text refresh" : "backfill")}: eligible={ids.Count}, updated={added}, unchanged={ids.Count - added}");
    }
}
