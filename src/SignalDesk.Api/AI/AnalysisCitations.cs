using System.Text.RegularExpressions;
using SignalDesk.Api.Contracts;

namespace SignalDesk.Api.AI;

public static partial class AnalysisCitations
{
    public static bool Valid(BriefDraft draft, Signal[] evidence)
    {
        if (string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Length > 500 || draft.Title.Contains('<') ||
            string.IsNullOrWhiteSpace(draft.Text) || draft.Text.Length > 16000 || draft.Text.Contains('<') ||
            draft.RecordIds.Length == 0 || draft.RecordIds.Any(id => evidence.All(e => !string.Equals(e.Id, id, StringComparison.Ordinal)))) return false;
        var statements = TypeSafeDecisionService.BriefStatements(draft.Text);
        var cited = Citation().Matches(draft.Text).Select(m => m.Groups["id"].Value).ToHashSet(StringComparer.Ordinal);
        return statements.Length > 0 && statements.All(s => Citation().IsMatch(s)) &&
            cited.SetEquals(draft.RecordIds) && cited.All(id => evidence.Any(e => string.Equals(e.Id, id, StringComparison.Ordinal)));
    }

    [GeneratedRegex(@"\[(?<id>[^\]\r\n]+)\]", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 100)]
    private static partial Regex Citation();
}
