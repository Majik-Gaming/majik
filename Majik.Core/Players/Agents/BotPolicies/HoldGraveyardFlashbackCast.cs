namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldGraveyardFlashbackCast() : CastHold(120)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition?.Effect is Definitions.EffectDef.GrantGraveyardFlashback
            && !CastJudge.OpensOwnManaFlashback(cast.Game, cast.Card, cast.Alternative);
}
