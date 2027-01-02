using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AffordableActivation() : ActivationCheck(70)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => !ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(ability)
            && (TapCostPolicy.HasCountedTap(ability) || GraveyardReturnPolicy.Judges(ability)
            || GraveyardDrawActivation.Judges(ability)
            || LifeGainRiderPolicy.JudgesProhibition(ability)
            || GroupDamageActivation.Judges(ability)
            || EndStepActivationWorth.IsCombatActivation(ability) || EndStepActivationWorth.IsDelayedShield(ability)
            || ability is ActivatedAbility { Definition: Definitions.ActivatedAbilityDef frame }
                && RoleAndIncubatorPolicy.Judges(frame.Effect, ability.Source)
            || ability is ActivatedAbility { AnyPlayerMayActivate: true }
            || ability is ActivatedAbility
                {
                    Definition: Definitions.ActivatedAbilityDef
                    {
                        Effect: Definitions.EffectDef.RestrictCombat { Requirement: not null }
                            or Definitions.EffectDef.PreventNextFromChosenSource or Definitions.EffectDef.CounterSpell
                            or Definitions.EffectDef.PreventAllDamageThisTurn or Definitions.EffectDef.LookAssignments
                            or Definitions.EffectDef.ExileTopForPlay or Definitions.EffectDef.FlipCoins,
                    },
                }
            ? new Game.Offering.OfferDryRun(game, self.Game?.Services.Effects).WhyNotActivate(ability) is null
                && TapCostPolicy.WorthActivating(ability, game)
            : ability.Costs.All(cost => cost.CanPay(self)));
}
