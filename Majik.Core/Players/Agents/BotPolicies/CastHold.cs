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

    /// <summary>Whether a spell whose plain form is held is worth casting kicked (CR 702.33g). A change of the turn that waits for
    /// combat waits with its kicker.</summary>
    internal static bool WorthOnlyKicked(ImmutableArray<CastHold> rules, ICard card, IAlternativeCost? alternative, GameContext game) =>
        game.SpellDefinitions?.Invoke(card, game.Self) is { Kicked: not null }
        && (PreferredOffer(rules, card, alternative, game)?.AdditionalCosts
            ?? (TurnChangePolicy.IsForCombat(card, game) ? null : KickedSpellWorth.Payable(card, alternative, game))) is { } kicked
        && !Any(rules, new(game, game.Self, card, alternative, kicked));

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
        return cast.Definition is { FusedHalves: not null } fused && AnyOfAHalf(rules, cast, fused);
    }

    private static bool AnyOfAHalf(ImmutableArray<CastHold> rules, CastHoldQuestion cast, SpellDefinition fused) =>
        fused.HasIdleHalf(half => Any(rules, cast.Of(half)));
}

internal struct CastHoldQuestion(GameContext game, Player self, ICard card, IAlternativeCost? alternative,
    IReadOnlyList<IAdditionalCost>? additional = null, string? permissionId = null)
{
    private SpellDefinition? _definition;
    private bool _readDefinition;

    internal GameContext Game => game;
    internal Player Self => self;
    internal ICard Card => card;
    internal IAlternativeCost? Alternative => alternative;
    internal IReadOnlyList<IAdditionalCost>? Additional => additional;
    internal string? PermissionId => permissionId;

    /// <summary>The same question of one half of a fused spell.</summary>
    internal readonly CastHoldQuestion Of(SpellDefinition half) =>
        new(game, self, card, alternative, additional, permissionId) { _definition = half, _readDefinition = true };

    /// <summary>The spell as it is announced: a kicked one is judged by what it does kicked (CR 702.33g).</summary>
    internal SpellDefinition? Definition
    {
        get
        {
            if (!_readDefinition)
            {
                _definition = game.SpellDefinitions?.Invoke(card, self);
                if (_definition is { Kicked: not null }) _definition = _definition.AsAnnounced(additional, alternative);
                _readDefinition = true;
            }
            return _definition;
        }
    }
}
