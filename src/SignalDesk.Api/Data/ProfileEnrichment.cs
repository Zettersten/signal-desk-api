using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Data;

public sealed class ProfileEnrichment(IDbContextFactory<DeskDb> factory, TimeProvider clock)
{
    public async Task<ProfileEnrichmentResult> ImportAsync(string json, bool apply, CancellationToken ct)
    {
        var batch = Wire.Decode<ProfileEnrichmentBatch>(json);
        Validate(batch);
        var hash = CatalogStore.Hash(json);
        return await DatabaseTransaction.RunAsync(factory, "publication", async (db, token) =>
        {
            if (!await db.Dataset.AnyAsync(x => x.Mode == "live", token))
                throw new InvalidOperationException("Profile research only applies to a live dataset.");
            var competitors = await db.Competitors.ToDictionaryAsync(x => x.Id, StringComparer.Ordinal, token);
            var publishers = await db.Publishers.ToDictionaryAsync(x => x.Id, StringComparer.Ordinal, token);
            if (!competitors.Keys.Order(StringComparer.Ordinal).SequenceEqual(batch.Competitors.Select(x => x.Id).Order(StringComparer.Ordinal), StringComparer.Ordinal) ||
                !publishers.Keys.Order(StringComparer.Ordinal).SequenceEqual(batch.Publishers.Select(x => x.Id).Order(StringComparer.Ordinal), StringComparer.Ordinal))
                throw new InvalidOperationException("The enrichment set must exactly match all production profile identities.");
            var revisions = await db.ProfileRevisions.Where(x => x.BatchId == batch.Id).ToArrayAsync(token);
            if (revisions.Any(x => !string.Equals(x.ManifestSha256, hash, StringComparison.Ordinal)))
                throw new InvalidOperationException("An applied batch ID cannot be reused with different content.");
            var count = 0;
            foreach (var next in batch.Competitors)
            {
                var row = competitors[next.Id];
                if (await MergeCompetitorAsync(db, row, next, batch, hash, revisions, token)) count++;
            }
            var publisherCount = 0;
            foreach (var next in batch.Publishers)
            {
                var row = publishers[next.Id];
                if (revisions.Any(x => string.Equals(x.Entity, "publisher", StringComparison.Ordinal) && string.Equals(x.EntityId, next.Id, StringComparison.Ordinal))) continue;
                CheckAge(Wire.Decode<Publisher>(row.ProfileJson).Research, batch);
                AddRevision(db, "publisher", row.Id, row.ProfileJson, Wire.Encode(next), batch, hash);
                row.ProfileJson = Wire.Encode(next);
                // Fetch permissions and approved source URLs are managed independently from descriptive profiles.
                publisherCount++;
            }
            if (apply) await db.SaveChangesAsync(token);
            return new ProfileEnrichmentResult(batch.Id, apply, count, publisherCount, revisions.Length);
        }, ct);
    }

    private async Task<bool> MergeCompetitorAsync(DeskDb db, CompetitorRow row, Competitor next, ProfileEnrichmentBatch batch,
        string hash, ProfileRevision[] revisions, CancellationToken ct)
    {
        if (revisions.Any(x => string.Equals(x.Entity, "competitor", StringComparison.Ordinal) && string.Equals(x.EntityId, next.Id, StringComparison.Ordinal))) return false;
        var current = Wire.Decode<Competitor>(row.ProfileJson);
        CheckAge(current.Research, batch);
        var hasOverviewFact = await db.Facts.AnyAsync(x => x.CompetitorId == row.Id && x.Approved && x.Kind == "overview", ct);
        var merged = next with
        {
            Activity = current.Activity,
            Overview = hasOverviewFact ? current.Overview : next.Overview,
            FoundedYear = current.FoundedYear ?? next.FoundedYear,
            Incorporated = current.Incorporated ?? next.Incorporated,
            Capabilities = current.Capabilities.Where(x => x.VerifiedUtc is null).Concat(next.Capabilities).DistinctBy(x => x.Name, StringComparer.Ordinal).ToArray(),
            Financials = next.Financials.Select(f => current.Financials.FirstOrDefault(x => string.Equals(x.Label, f.Label, StringComparison.Ordinal) && x.Value is not null) ?? f).ToArray()
        };
        AddRevision(db, "competitor", row.Id, row.ProfileJson, Wire.Encode(merged), batch, hash);
        row.ProfileJson = Wire.Encode(merged);
        return true;
    }

    private void AddRevision(DeskDb db, string entity, string id, string before, string after, ProfileEnrichmentBatch batch, string hash) =>
        db.ProfileRevisions.Add(new()
        {
            Id = CatalogStore.Hash(batch.Id + ":" + entity + ":" + id),
            BatchId = batch.Id,
            Entity = entity,
            EntityId = id,
            BeforeJson = before,
            AfterJson = after,
            ManifestSha256 = hash,
            AppliedUtc = clock.GetUtcNow().UtcDateTime
        });

    private static void CheckAge(ProfileResearch? existing, ProfileEnrichmentBatch batch)
    {
        if (existing?.AsOfUtc > batch.AsOfUtc) throw new InvalidOperationException("Cannot replace newer profile research with an older batch.");
    }

    public static void Validate(ProfileEnrichmentBatch batch)
    {
        if (string.IsNullOrWhiteSpace(batch.Id) || batch.AsOfUtc.Kind != DateTimeKind.Utc || batch.AsOfUtc > DateTime.UtcNow.AddMinutes(5) ||
            batch.Competitors.Length == 0 || batch.Publishers.Length == 0 ||
            batch.Competitors.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != batch.Competitors.Length ||
            batch.Publishers.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != batch.Publishers.Length)
            throw new InvalidDataException("Invalid enrichment batch identity, time, or duplicate profiles.");
        foreach (var profile in batch.Competitors)
        {
            ValidateResearch(profile.Research, batch);
            if (string.IsNullOrWhiteSpace(profile.Overview) || profile.Capabilities.Length < 2 ||
                profile.Capabilities.Any(c => !Wire.Categories.Contains(c.Category) || c.VerifiedUtc is null ||
                    !profile.Research!.Sources.Any(s => string.Equals(s.Url, c.SourceUrl, StringComparison.Ordinal))))
                throw new InvalidDataException($"Missing sourced capabilities for {profile.Id}.");
            ValidateAssets(profile.Logo, profile.Icon, profile.LogoKind);
        }
        foreach (var profile in batch.Publishers)
        {
            ValidateResearch(profile.Research, batch);
            if (string.IsNullOrWhiteSpace(profile.Overview) || string.IsNullOrWhiteSpace(profile.Kind))
                throw new InvalidDataException($"Missing publisher qualification for {profile.Id}.");
            ValidateAssets(profile.Logo, profile.Icon, profile.LogoKind);
        }
    }

    private static void ValidateResearch(ProfileResearch? research, ProfileEnrichmentBatch batch)
    {
        if (research is null || !string.Equals(research.BatchId, batch.Id, StringComparison.Ordinal) || research.Sources.Length == 0 ||
            research.AsOfUtc != batch.AsOfUtc || research.Sources.Any(s => !Uri.TryCreate(s.Url, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, "https", StringComparison.Ordinal) || s.RetrievedUtc > batch.AsOfUtc || string.IsNullOrWhiteSpace(s.Access)))
            throw new InvalidDataException("Profile research requires timestamped HTTPS evidence and a matching batch.");
    }

    private static void ValidateAssets(string? logo, string? icon, string? kind)
    {
        foreach (var path in new[] { logo, icon })
            if (path is null || !path.StartsWith("/media/brands/", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal) ||
                !(path.EndsWith(".png", StringComparison.Ordinal) || path.EndsWith(".svg", StringComparison.Ordinal)))
                throw new InvalidDataException("Profile assets must be local verified images or explicit generated placeholders.");
        if (kind is not ("official" or "sample")) throw new InvalidDataException("Unknown logo attribution.");
    }
}
