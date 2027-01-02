using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SharedInstructionActivation() : ActivationCheck(225, 125)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        GroupDamageActivation.Judges(ability) || InstructionWorth.ActivationGain(ability, game) is null or > 0;

    internal override bool OffersCombatBoost(IActivatedAbility ability) =>
        EndStepActivationWorth.IsCombatActivation(ability) || Switches(ability);

    private static bool Switches(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame }
        && SwitchPowerAndToughnessPolicy.Find(frame.Effect) is not null;

    internal override bool Reconsiders(IActivatedAbility ability) =>
        ability is ActivatedAbility { OnceEachTurn: false, Definition: ActivatedAbilityDef { Effect: EffectDef.PreventDamage or EffectDef.PreventAllDamageThisTurn or EffectDef.RedirectDamage } }
        || EndStepActivationWorth.RepeatsShield(ability) || EndStepActivationWorth.RepeatsCombatBoost(ability)
        || Switches(ability);
}
