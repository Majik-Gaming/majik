using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>One contribution to a cast's value beyond its immediate effect.</summary>
internal abstract class FutureCastValue(int engine, int client) : DecisionPolicy(engine, client, 0)
{
    internal abstract double Score(GameContext game, ICard card, bool client);

    internal static double Total(ImmutableArray<FutureCastValue> rules, GameContext game, ICard card, bool client = false)
    {
        double total = 0;
        for (var i = 0; i < rules.Length; i++)
            total += rules[i].Score(game, card, client);
        return total;
    }
}
