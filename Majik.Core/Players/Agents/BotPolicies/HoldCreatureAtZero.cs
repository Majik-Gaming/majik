using Majik.Core.Costs;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldCreatureAtZero() : CastHold(150)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => CastJudge.WastedAtZero(cast.Card) && (cast.Alternative is null or IFaceCastCost
            ? EngineXChoice.LargestX(cast.Game, cast.Card, cast.Alternative) == 0
            : cast.Alternative.AlternativeManaCost?.HasX != true);
}
