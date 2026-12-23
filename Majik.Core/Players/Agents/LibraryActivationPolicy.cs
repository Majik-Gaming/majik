using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for an activated ability whose definition only scries, surveils or mills
/// (CR 701.17, 701.22, 701.25). A look is worth about a point for each card looked at, and a mill is worth
/// nothing to a bot that reads no graveyard. So it mills nobody, looks at nothing when its library is empty,
/// and gives up a permanent it chooses only when that permanent is worth less than the look or comes back.
/// </summary>
public static class LibraryActivationPolicy
{
    /// <summary>False when <paramref name="self"/> should not activate <paramref name="ability"/>; true for every
    /// ability this rule does not judge.</summary>
    public static bool WorthActivating(IActivatedAbility ability, Player self)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(self);
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame }) return true;
        if (frame.Effect is EffectDef.Mill) return false;
        if (frame.Effect is not EffectDef.LibraryLook { Count: QuantityDef.Fixed count }) return true;
        if (self.Zones.Library.Count == 0) return false;
        return ability.Costs.OfType<ISacrificeChoiceCost>().All(cost =>
            SacrificeTradePolicy.LeastValuableFirst(cost.EligiblePermanents(self), ability.Source).FirstOrDefault() is { } fodder
            && (CreatureSacrificeActivationPolicy.ReturnsWhenItDies(fodder)
                || SacrificeTradePolicy.GiveUpValue(fodder) < count.Value));
    }
}
