using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for an activated ability whose definition only scries, surveils or mills
/// (CR 701.17, 701.22, 701.25): they mill nobody, for a mill is worth nothing to a bot that reads no graveyard,
/// and look at nothing when the library is empty. An ability that gives up a permanent its controller chooses is
/// not judged here: <see cref="CreatureSacrificeActivationPolicy"/> weighs what it buys.
/// </summary>
public static class LibraryActivationPolicy
{
    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility
        {
            Definition: ActivatedAbilityDef { Effect: EffectDef.Mill or EffectDef.LibraryLook { Count: QuantityDef.Fixed } }
        }
        && !ability.Costs.OfType<ISacrificeChoiceCost>().Any();

    /// <summary>False when <paramref name="self"/> should not activate <paramref name="ability"/>; true for every
    /// ability this rule does not judge.</summary>
    public static bool WorthActivating(IActivatedAbility ability, Player self)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(self);
        return !Judges(ability)
            || ((ActivatedAbility)ability).Definition is ActivatedAbilityDef { Effect: EffectDef.LibraryLook }
                && self.Zones.Library.Count > 0;
    }
}
