using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Tests;

public sealed class HostedDeskFactory(PostgresFixture database, string mode, bool collectors = false,
    Action<IServiceCollection>? customize = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("Desk:DatabaseProvider", "Postgres");
        builder.UseSetting("SIGNAL_DESK_CONNECTION", database.ConnectionString);
        builder.UseSetting("Desk:Mode", mode);
        builder.UseSetting("Desk:EnableLiveAi", collectors ? "true" : "false");
        builder.UseSetting("Desk:EnableCollectors", collectors ? "true" : "false");
        builder.UseSetting("Desk:InitializeDatabase", "false");
        if (collectors)
        {
            builder.UseSetting("Desk:DailyBudgetUsd", "1");
            foreach (var name in new[] { "PlannerModel", "TransformerModel", "BriefModel" }) builder.UseSetting("AiServices:" + name, "offline-model");
            foreach (var name in new[] { "OpenAiReserveUsd", "DecisionReserveUsd", "SearchQueryReserveUsd" }) builder.UseSetting("AiServices:" + name, "0.1");
            foreach (var key in new[] { "OPENAI_API_KEY", "PERPLEXITY_API_KEY", "TYPESAFE_API_KEY" }) builder.UseSetting(key, "offline-placeholder");
        }
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextFactory<DeskDb>>();
            services.AddSingleton<IDbContextFactory<DeskDb>>(database);
            customize?.Invoke(services);
        });
    }
}
