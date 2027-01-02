using Majik.Core.Cards.Types;
using Majik.Core.Cards;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnneededSwitchCast() : CastHold(345, client: 345)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { } spell || SwitchPowerAndToughnessPolicy.Find(spell.Effect) is not { } change) return false;
        if (SwitchPowerAndToughnessPolicy.Pending(cast.Game)) return true;
        var cantrip = SwitchPowerAndToughnessPolicy.Cantrip(spell.Effect) && PairedDrawPolicy.Expected(cast.Self, 1) > 0;
        if (cantrip && cast.Self.Zones.Library.Count - PairedDrawPolicy.CommittedTakes(cast.Game, cast.Self) <= 1) return true;
        var gain = SwitchPowerAndToughnessPolicy.Gain(cast.Game, cast.Card, change,
            spell.TargetRequests.Select(request => request.Spec).ToArray(), spell: true,
            beforeAttacks: CurrentCharacteristics.HasType(cast.Card, CardType.Sorcery));
        return cantrip ? gain < 0 : gain <= 0;
    }
}
