using Majik.Bot.Diagnostics;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.Heuristic;

/// <summary>Choose a target for the heuristic strategy or its search callers.</summary>
public static class TargetPolicy
{
    public static IReadOnlyList<object> Pick(
        GameContext ctx, Player self, TargetRequest request,
        IBotDecisionSink? sink = null)
    {
        object? aim = null;
        var rules = request.CopyRetarget is null ? ClientBotPolicies.TargetChoiceList.Strategy
            : ClientBotPolicies.TargetChoiceList.BeforeRetarget;
        if (TargetChoice.First(rules, ctx, self, request, ref aim) is { } picks) return picks;
        if (request.CopyRetarget is { } copy) return ClientTargetRanking.PickNewTargets(ctx, self, request, copy, sink);
        return ClientTargetRanking.Pick(ctx, self, request, sink);
    }

    internal static double ScoreForEffect(object candidate, Player self, TargetEffect effect) =>
        ClientTargetRanking.ScoreForEffect(candidate, self, effect);
}
