using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.Data;

public static class MarketCompanyRegistry
{
    public static async Task ImportAsync(DeskDb db, CancellationToken ct)
    {
        var entries = Wire.Decode<MarketCompanySeed[]>(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "data/seeds/market-companies.json"), ct));
        foreach (var entry in entries)
        {
            if (await db.Competitors.AnyAsync(x => x.Id == entry.Id, ct)) continue;
            var profile = new Competitor(entry.Id, entry.Name, entry.Mark, entry.Tone,
                "Profile awaiting evidence-backed research.",
                new("/media/profile-placeholder.svg", $"Illustrative placeholder for {entry.Name}", "Illustrative placeholder; not company imagery."),
                [], new[] { "Market value", "Earnings", "Revenue", "Funding" }.Select(label => new Financial(label, "No verified coverage yet.")).ToArray(),
                [], entry.Website);
            db.Competitors.Add(new()
            {
                Id = entry.Id,
                Name = entry.Name,
                AliasesJson = Wire.Encode(new[] { entry.Name, entry.Id }),
                ProfileJson = Wire.Encode(profile)
            });
        }
    }
}
