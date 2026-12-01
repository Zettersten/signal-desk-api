using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Data;

public static class PublisherRegistry
{
    public static async Task ImportAsync(DeskDb db, CancellationToken ct)
    {
        var profiles = Wire.Decode<Publisher[]>(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "data/seeds/additional-publishers.json"), ct));
        foreach (var profile in profiles)
        {
            var exists = db.Publishers.Local.Any(x => string.Equals(x.Id, profile.Id, StringComparison.Ordinal)) ||
                await db.Publishers.AnyAsync(x => x.Id == profile.Id, ct);
            if (exists) continue;
            db.Publishers.Add(new()
            {
                Id = profile.Id,
                Name = profile.Name,
                Website = profile.Website,
                TopicsJson = Wire.Encode(profile.Topics ?? []),
                ProfileJson = Wire.Encode(profile)
            });
            db.Sources.Add(new()
            {
                Id = profile.Id,
                PublisherId = profile.Id,
                Url = profile.Website,
                NextDueUtc = DateTime.UtcNow,
                Status = "pending-approval"
            });
        }
    }
}
