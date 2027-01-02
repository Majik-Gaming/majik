using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots pass on activations that mill their own library or every library (CR 701.17).
/// They scry or surveil when their library has cards (CR 701.22, 701.25).
/// <see cref="CreatureSacrificeActivationPolicy"/> weighs costs that offer a choice of permanent to sacrifice.
/// </summary>
public static class LibraryActivationPolicy
{
    internal static bool WorthActivating(Game.GameContext game, IActivatedAbility ability) =>
        BotPolicies.TopSelection.Allows(game, ability) && WorthActivating(ability, game.Self)
        && (ability is not ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.SearchForLands search } }
            || SearchWorth.Gain(game.Self, search, game) > 0);

    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility
        {
            Definition: ActivatedAbilityDef { Effect: EffectDef.Mill { Who: Drawers.You or Drawers.Each { Group: DamagedPlayers.Each } }
                or EffectDef.LibraryLook { Count: QuantityDef.Fixed } }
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
