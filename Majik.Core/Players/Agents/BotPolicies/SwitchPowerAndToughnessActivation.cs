using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SwitchPowerAndToughnessActivation() : ActivationCheck(365, client: 365)
{
    internal override bool OffersCombatBoost(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame }
        && SwitchPowerAndToughnessPolicy.Find(frame.Effect) is not null;

    internal override bool Reconsiders(IActivatedAbility ability) => OffersCombatBoost(ability);

    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame } activated
        || SwitchPowerAndToughnessPolicy.Find(frame.Effect) is not { } change
        || !SwitchPowerAndToughnessPolicy.WaitsToActivate(game, activated, frame, change);
}
