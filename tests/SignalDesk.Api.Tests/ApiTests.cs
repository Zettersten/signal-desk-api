using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Tests;

public sealed class ApiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    [Fact]
    public async Task Catalog_is_live_and_preserves_profile_fields()
    {
        using var factory = new DeskFactory();
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/v1/catalog", Ct);
        response.EnsureSuccessStatusCode();
        var catalog = (await response.Content.ReadFromJsonAsync<Catalog>(Wire.Json, Ct))!;
        Assert.Equal("live", catalog.Mode);
        Assert.Empty(catalog.Records);
        Assert.Equal(17, catalog.Competitors.Length);
        Assert.Equal(110, catalog.Publishers.Length);
        foreach (var competitor in catalog.Competitors)
        {
            Assert.False(string.IsNullOrEmpty(competitor.Image.Src));
            Assert.Equal(4, competitor.Financials.Length);
        }
        using var conditional = new HttpRequestMessage(HttpMethod.Get, "/v1/catalog");
        conditional.Headers.IfNoneMatch.Add(response.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await client.SendAsync(conditional, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);
    }

    [Fact]
    public async Task Brief_rejects_records_outside_the_live_catalog()
    {
        using var factory = new DeskFactory();
        using var client = factory.CreateClient();
        var record = new Signal("missing-record", "blacksky", "spacenews", "BlackSky", "SpaceNews", "Unknown", "Unknown summary.",
            [new Paragraph("p1", "Unknown evidence.")], "2026-11-24T14:16:47Z", "Earth Observation", 50, "14:16", "B", "blue");
        var response = await client.PostAsJsonAsync("/v1/briefs",
            new BriefInput([record], "Compare market position", "Strategy leadership", "Summarize"), Wire.Json, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"records\":[],\"objective\":\"x\",\"audience\":\"Strategy leadership\"}")]
    public async Task Invalid_briefs_are_client_errors(string body)
    {
        using var factory = new DeskFactory();
        using var client = factory.CreateClient();
        var response = await client.PostAsync("/v1/briefs", new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Scalar_and_OpenApi_expose_real_contracts_without_provider_calls()
    {
        using var factory = new DeskFactory();
        using var client = factory.CreateClient();
        Assert.Contains("Signal Desk API", await client.GetStringAsync("/scalar/v1", Ct));
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);
        var paths = document.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/v1/catalog", out _));
        Assert.True(paths.TryGetProperty("/v1/briefs", out _));
        Assert.True(paths.TryGetProperty("/v1/ai/services", out _));
        var services = await client.GetStringAsync("/v1/ai/services", Ct);
        Assert.Contains("typesafe-decisions", services);
        Assert.Contains("perplexity-search", services);
        Assert.DoesNotContain("API_KEY", services);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.PostAsJsonAsync("/v1/ingestion/runs", new { sourceId = "spacenews" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Live_seed_imports_all_sources_without_sample_financials()
    {
        using var factory = new DeskFactory("live");
        using var client = factory.CreateClient();
        var catalog = (await client.GetFromJsonAsync<Catalog>("/v1/catalog", Wire.Json, Ct))!;
        Assert.Equal("live", catalog.Mode);
        Assert.Empty(catalog.Records);
        Assert.Equal(110, catalog.Publishers.Length);
        Assert.All(catalog.Competitors, c =>
        {
            Assert.Null(c.Incorporated);
            Assert.All(c.Financials, f => Assert.Null(f.Value));
        });
        var sources = await client.GetFromJsonAsync<JsonElement[]>("/v1/sources", Ct);
        Assert.Equal(110, sources!.Length);
        Assert.All(sources, s => Assert.False(s.GetProperty("approved").GetBoolean()));
    }

    [Fact]
    public async Task Production_never_falls_back_to_local_sqlite()
    {
        using var factory = new DeskFactory(environment: "Production");
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/v1/catalog", Ct)).StatusCode);
    }

    [Fact]
    public async Task Production_Scalar_and_OpenApi_are_public_without_database_or_auth_configuration()
    {
        using var factory = new DeskFactory(environment: "Production");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var scalar = await client.GetAsync("/scalar/v1", Ct);
        Assert.Equal(HttpStatusCode.OK, scalar.StatusCode);
        Assert.Contains("Signal Desk API", await scalar.Content.ReadAsStringAsync(Ct));
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);
        Assert.True(document.GetProperty("paths").TryGetProperty("/v1/catalog", out _));
        Assert.DoesNotContain("\"securitySchemes\"", document.GetRawText());
        foreach (var route in document.GetProperty("paths").EnumerateObject())
            foreach (var operation in route.Value.EnumerateObject())
                if (operation.Value.ValueKind == JsonValueKind.Object && operation.Value.TryGetProperty("security", out var security))
                    Assert.Equal(0, security.GetArrayLength());
        var root = await client.GetAsync("/", Ct);
        Assert.Equal(HttpStatusCode.Redirect, root.StatusCode);
        Assert.Equal("/scalar/v1", root.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready", Ct)).StatusCode);
    }

    [Fact]
    public async Task Resource_routes_pagination_and_cors_are_bounded()
    {
        using var factory = new DeskFactory();
        using var client = factory.CreateClient();
        var page = (await client.GetFromJsonAsync<SignalPageProxy>("/v1/signals?limit=2", Wire.Json, Ct))!;
        Assert.Empty(page.Records);
        Assert.Null(page.NextCursor);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/signals/missing", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/v1/signals?limit=1000", Ct)).StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Options, "/v1/briefs");
        request.Headers.Add("Origin", "https://untrusted.example");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        var cors = await client.SendAsync(request, Ct);
        Assert.False(cors.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Summary_route_validates_ids_and_reports_missing_signals()
    {
        using var factory = new DeskFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/signals/missing/summary", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/v1/signals/{new string('a', 81)}/summary", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/v1/signals/bad.id/summary", Ct)).StatusCode);
    }

    [Fact]
    public void Signal_serializes_image_as_null_when_absent_and_has_no_sample_flag()
    {
        var signal = new Signal("signal-1", "blacksky", "spacenews", "BlackSky", "SpaceNews", "Title", "Summary.",
            [new Paragraph("p1", "Evidence.")], "2026-11-24T14:16:47Z", "Earth Observation", 50, "14:16", "B", "blue");
        var json = Wire.Encode(signal);
        Assert.Contains("\"image\":null", json);
        Assert.DoesNotContain("sample", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("rebound.attacker.example", null)]
    [InlineData("localhost", "https://untrusted.example")]
    public async Task Api_does_not_require_authentication(string host, string? origin)
    {
        using var factory = new DeskFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/ai/services");
        request.Headers.Host = host;
        if (origin is not null) request.Headers.Add("Origin", origin);
        var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(response.Headers.WwwAuthenticate);
    }

    public sealed record SignalPageProxy(Signal[] Records, string? NextCursor);
}
