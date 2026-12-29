using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A reason to play another affordable cast before the one the bot chose.</summary>
internal abstract class CastSetup(int engine, int client) : DecisionPolicy(engine, client, 0)
{
    internal abstract bool Prefers(GameContext game, CastSetupBid first, CastSetupBid next);

    private static bool AnyPrefers(ImmutableArray<CastSetup> rules, GameContext game, CastSetupBid first, CastSetupBid next)
    {
        foreach (var rule in rules)
            if (rule.Prefers(game, first, next)) return true;
        return false;
    }

    internal static bool Any(ImmutableArray<CastSetup> rules, GameContext game, PriorityAction setup, PriorityAction.CastSpell followUp) =>
        setup is PriorityAction.CastSpell first
        && AnyPrefers(rules, game, new(first.Card, first.AlternativeCost), new(followUp.Card, followUp.AlternativeCost));

    internal static (ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority) First(ImmutableArray<CastSetup> rules,
        GameContext game, List<(ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority)> bids,
        (ICard Card, ManaCost Cost, IAlternativeCost? Alt, int Priority) chosen,
        Func<ICard, IAlternativeCost?, bool> worthwhile)
    {
        var next = new CastSetupBid(chosen.Card, chosen.Alt, chosen.Cost);
        foreach (var bid in bids)
            if (AnyPrefers(rules, game, new(bid.Card, bid.Alt, bid.Cost), next) && worthwhile(bid.Card, bid.Alt))
                return bid;
        return chosen;
    }
}

internal readonly record struct CastSetupBid(ICard Card, IAlternativeCost? Alternative, ManaCost? KnownCost = null)
{
    internal ManaCost CostIn(GameContext game) => KnownCost ?? CostReduction.GetEffectiveCost(Card, game.Self,
        game.AllPlayers, Alternative?.AlternativeManaCost, activePlayer: game.ActivePlayer);
}
