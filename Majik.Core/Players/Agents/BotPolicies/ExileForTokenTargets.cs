using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ExileForTokenTargets() : TargetChoice(40)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => request.Effect is Definitions.EffectDef.TokensForExiledCreatures
            && TargetEffect.OfRequest(game, self, request) is { ExchangeToken: not null } exchange
            ? Rank(request, self, exchange)
            : null;

    private static IReadOnlyList<object> Rank(TargetRequest request, Player self, TargetEffect exchange) =>
        request.LegalCandidates.OrderByDescending(candidate => exchange.ExchangeWorth(candidate, self))
            .Take(request.MinTargets).ToArray();
}
