using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A veto of a cast that the engine could otherwise offer.</summary>
internal abstract class CastHold(int engine, int client = 0, int beforeAttackers = 0) : DecisionPolicy(engine, client, beforeAttackers)
{
    internal abstract bool Holds(ref CastHoldQuestion cast);

    internal virtual PriorityAction.CastSpell? PreferOffer(ICard card, IAlternativeCost? alternative, GameContext game) => null;

    internal static PriorityAction.CastSpell? PreferredOffer(ImmutableArray<CastHold> rules,
        ICard card, IAlternativeCost? alternative, GameContext game)
    {
        foreach (var rule in rules)
            if (rule.PreferOffer(card, alternative, game) is { } offer) return offer;
        return null;
    }

    // The pre-attackers window opens a cast if any situational rule has a use for it.
    internal static bool All(ImmutableArray<CastHold> rules, CastHoldQuestion cast)
    {
        for (var i = 0; i < rules.Length; i++)
            if (!rules[i].Holds(ref cast))
                return false;
        return true;
    }

    internal static bool Any(ImmutableArray<CastHold> rules, CastHoldQuestion cast)
    {
        for (var i = 0; i < rules.Length; i++)
            if (rules[i].Holds(ref cast))
                return true;
        return false;
    }
}

internal struct CastHoldQuestion(GameContext game, Player self, ICard card, IAlternativeCost? alternative,
    IReadOnlyList<IAdditionalCost>? additional = null)
{
    private SpellDefinition? _definition;
    private bool _readDefinition;

    internal GameContext Game => game;
    internal Player Self => self;
    internal ICard Card => card;
    internal IAlternativeCost? Alternative => alternative;
    internal IReadOnlyList<IAdditionalCost>? Additional => additional;

    internal SpellDefinition? Definition
    {
        get
        {
            if (!_readDefinition)
            {
                _definition = game.SpellDefinitions?.Invoke(card, self);
                _readDefinition = true;
            }
            return _definition;
        }
    }
}
