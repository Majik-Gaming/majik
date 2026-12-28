using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Null passes the question on. Zero is a choice of X.</summary>
internal abstract class XChoice(int engine, int client = 0) : DecisionPolicy(engine, client, 0)
{
    internal sealed override bool FirstAnswerWins => true;

    internal abstract int? Choose(in XQuestion question);

    internal static int? First(ImmutableArray<XChoice> rules, in XQuestion question)
    {
        for (var i = 0; i < rules.Length; i++)
            if (rules[i].Choose(question) is { } x)
                return x;
        return null;
    }
}

internal readonly record struct XQuestion(GameContext Game, Player Self, ICard Source, SpellDefinition? Definition,
    IAlternativeCost? Alternative = null, ActivatedAbility? Activation = null);
