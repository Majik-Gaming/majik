using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with a spell whose every instruction says it would do nothing now: a bolster without a creature (CR 701.39a).
/// An announced X and a grant to the graveyard are judged by their own rules; the client's bot asks in its own rule.</summary>
internal sealed class HoldCastThatChangesNothing() : CastHold(91)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { Effect: not (null or EffectDef.GrantGraveyardFlashback), HasVariableX: false } spell
        && !spell.WouldChange(new SpellEmptinessProbe(cast.Game, cast.Self, X: null) { Spell = cast.Card as Card });
}
