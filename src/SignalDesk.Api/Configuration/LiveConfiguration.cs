namespace SignalDesk.Api.Configuration;

public static class LiveConfiguration
{
    public static void Validate(DeskOptions desk, AiOptions ai, IConfiguration configuration)
    {
        if (desk.EnableCollectors && !desk.EnableLiveAi)
            throw new InvalidOperationException("Enable live AI before enabling collectors.");
        if (!desk.EnableLiveAi) return;
        if (!string.Equals(desk.Mode, "live", StringComparison.Ordinal) || desk.DailyBudgetUsd <= 0 ||
            desk.DailyDocuments <= 0 || desk.DailySearchQueries <= 0 || ai.OpenAiReserveUsd <= 0 || ai.DecisionReserveUsd <= 0 ||
            ai.SearchQueryReserveUsd <= 0)
            throw new InvalidOperationException("Live AI requires live mode and positive daily limits and per-call reservations.");
        foreach (var key in new[] { "OPENAI_API_KEY", "PERPLEXITY_API_KEY", "TYPESAFE_API_KEY" })
            if (string.IsNullOrWhiteSpace(configuration[key]) || configuration[key]!.StartsWith("@Microsoft.KeyVault(", StringComparison.Ordinal))
                throw new InvalidOperationException($"Configure a resolved {key} before enabling live AI.");
        if (string.IsNullOrWhiteSpace(ai.PlannerModel) || string.IsNullOrWhiteSpace(ai.TransformerModel) ||
            string.IsNullOrWhiteSpace(ai.BriefModel) || string.IsNullOrWhiteSpace(ai.TypeSafeModel))
            throw new InvalidOperationException("Configure all AI model roles before enabling live AI.");
    }
}
