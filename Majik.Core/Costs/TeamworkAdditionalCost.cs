using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Costs;

/// <summary>CR 702.194a: the announced spell price taps the chosen creatures during cost payment.</summary>
internal sealed class TeamworkAdditionalCost(int power) : TapCreaturesWithTotalPowerCost(power, preserveBlockers: true), IAdditionalCost
{
    private protected override OptionalPriceKind? PaidPrice => OptionalPriceKind.Teamwork;

    bool IAdditionalCost.Pay(Player caster)
    {
        var eligible = EligibleToTap(caster);
        var picks = Chosen ?? Requirement.Fewest(eligible);
        if (picks is null || !picks.All(eligible.Contains) || Requirement.Refusal(picks) is not null) return false;
        PayByTapping(caster, picks);
        return true;
    }
}
