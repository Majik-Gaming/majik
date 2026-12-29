using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with a spell that is one instruction under a graveyard count: it does nothing until the count is met
/// (CR 608.2c), and the spell itself is not in the graveyard yet as it is asked (CR 608.2n).</summary>
internal sealed class HoldUnmetGraveyardCast() : CastHold(87)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && GainsNothing(cast.Game, cast.Card, spell);

    /// <summary>Whether the count is not met, or what it allows would only take the caster's own permanents.</summary>
    internal static bool GainsNothing(GameContext game, ICard card, SpellDefinition spell) =>
        spell.Effect is EffectDef.Conditional { Condition: ConditionDef.GraveyardCount { AsksOnlyPlayers: true } count } whole
        && card is Card cast
        && (!count.HoldsFor(game.Self, cast, game.AllPlayers) || CastJudge.HarmsOnlyItsOwnGroup(whole.Then, game));
}
