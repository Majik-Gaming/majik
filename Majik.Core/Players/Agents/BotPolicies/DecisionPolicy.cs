using System.Collections.Immutable;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A stateless rule. Zero means the decision path does not use the rule.</summary>
internal abstract class DecisionPolicy(int engine, int client, int strategy)
{
    internal int EngineOrder => engine;
    internal int ClientOrder => client;
    internal int StrategyOrder => strategy;

    /// <summary>Whether the first rule that answers decides, so that the order changes the result.</summary>
    internal virtual bool FirstAnswerWins => false;

    /// <summary>The rules of one path. Only where the first answer wins must two rules not share a position: vetoes,
    /// checks and sums give the same result in any order, so two branches may both take the next number there.</summary>
    internal static ImmutableArray<T> InOrder<T>(IEnumerable<T> rules, Func<T, int> position) where T : DecisionPolicy
    {
        var ordered = rules.Where(rule => position(rule) > 0).OrderBy(position).ToImmutableArray();
        for (var i = 1; i < ordered.Length && ordered[i].FirstAnswerWins; i++)
        {
            if (position(ordered[i - 1]) == position(ordered[i]))
                throw new InvalidOperationException(
                    $"{ordered[i - 1].GetType().Name} and {ordered[i].GetType().Name} share position {position(ordered[i])}. The first answer wins here: give one of them a free number.");
        }
        return ordered;
    }
}
