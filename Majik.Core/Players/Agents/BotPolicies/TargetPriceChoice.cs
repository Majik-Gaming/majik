namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Keep the effect ranking primary. Among equally good targets, use the
/// cheaper cast quote from the same target prompt (CR 601.2f).</summary>
internal static class TargetPriceChoice
{
    internal static int ManaFor(TargetRequest? request, object candidate) =>
        request?.CandidateMana?.GetValueOrDefault(candidate) ?? 0;

    /// <summary>Of several targets the best ones that can be paid for together.</summary>
    internal static IReadOnlyList<object> Within(TargetRequest request, IReadOnlyList<object> picks) =>
        request.WithinPrice?.Invoke(picks) ?? picks;
}
