using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Tests;

public sealed class PublisherRegistryTests
{
    [Fact]
    public async Task Incremental_publisher_import_is_idempotent_and_preserves_operator_configuration()
    {
        var ct = TestContext.Current.CancellationToken;
        using var host = new DeskFactory("live");
        _ = host.CreateClient();
        await using var db = await host.Services.GetRequiredService<IDbContextFactory<DeskDb>>().CreateDbContextAsync(ct);
        var publisher = await db.Publishers.SingleAsync(x => x.Id == "rebel-space", ct);
        var profile = Wire.Decode<Publisher>(publisher.ProfileJson);
        publisher.ProfileJson = Wire.Encode(profile with { CollectionNotes = "Operator reviewed correction" });
        var source = await db.Sources.SingleAsync(x => x.Id == "rebel-space", ct);
        source.Approved = true; source.IntervalMinutes = 4320; source.Url = "https://rebelspacetech.com/";
        await db.SaveChangesAsync(ct);
        await SeedData.InitializeAsync(db, ct);
        await SeedData.InitializeAsync(db, ct);
        source = await db.Sources.SingleAsync(x => x.Id == "rebel-space", ct);
        publisher = await db.Publishers.SingleAsync(x => x.Id == "rebel-space", ct);
        Assert.Equal(110, await db.Publishers.CountAsync(ct));
        Assert.Equal(110, await db.Sources.CountAsync(ct));
        Assert.True(source.Approved);
        Assert.Equal(4320, source.IntervalMinutes);
        Assert.Equal("Operator reviewed correction", Wire.Decode<Publisher>(publisher.ProfileJson).CollectionNotes);
        Assert.False((await db.Sources.SingleAsync(x => x.Id == "earthtraq", ct)).Approved);
        Assert.NotEmpty(Wire.Decode<Publisher>((await db.Publishers.SingleAsync(x => x.Id == "kymeta", ct)).ProfileJson).Research!.Sources);
    }
}
