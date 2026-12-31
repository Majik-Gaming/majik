namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Keep the effect ranking primary. Among equally good targets, use the
/// cheaper cast quote from the same target prompt (CR 601.2f).</summary>
internal static class TargetPriceChoice
{
    internal static int ManaFor(TargetRequest? request, object candidate) =>
        request?.CandidateMana?.GetValueOrDefault(candidate) ?? 0;
}
