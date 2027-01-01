using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DelayedCombatActivation() : ActivationCheck(171, 171)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            { Definition: ActivatedAbilityDef definition, Source: Permanent source } activated) return true;
        var delay = definition.Effect as EffectDef.DelayedObjectAction;
        var restrictionRider = definition.Effect is EffectDef.Instructions
            { Steps: [EffectDef.RestrictCombat, EffectDef.DelayedObjectAction rider] } ? rider : null;
        if (restrictionRider is { Action: TokenFateAction.Sacrifice, Timing: TokenFateTiming.NextEndStep,
                Subjects: [Affected.AttachedHost] })
            return source.AttachedTo is Permanent host && AttackIsWorthIt(host, restrictionRider,
                SacrificeTradePolicy.GiveUpValue(source));
        var opensCombat = restrictionRider is not null;
        delay ??= restrictionRider;
        if (delay is not { Action: TokenFateAction.Destroy, Timing: TokenFateTiming.EndOfCombat }) return true;

        if (game.CurrentPhase is StepStateType.EndOfCombat) return false;
        var layers = self.Game?.Services.Effects;
        if (ActivationTargetPreview.Single(activated, game, layers) is not { } request) return false;
        return request.LegalCandidates.OfType<Permanent>().Any(target => opensCombat
            ? AttackIsWorthIt(target, delay, initialLoss: 0)
            : ContextOpponents.AreOpposed(self, target.Controller)
                && DelayedCombatValue.WillLeave(target, delay.Action, self)
                && !SacrificeSituation.IsDoomed(target)
                && self.Game?.Services.Triggers.AnyDelayed((target, self), static (waiting, at, _) =>
                    waiting.Program is TriggerProgram.DelayedActionProgram
                        { Action: TokenFateAction.Destroy, Timing: TokenFateTiming.EndOfCombat }
                    && waiting.Controller == at.self && waiting.About.Names(at.target)) != true);

        bool AttackIsWorthIt(Permanent attacker, EffectDef.DelayedObjectAction departure, int initialLoss)
        {
            var benefit = TurnChangeWorth.Unblockable(game, attacker);
            if (benefit <= 0) return false;
            if (game.Combat?.DefenderOf(attacker) is Player defender && defender.LifeTotal <= benefit) return true;
            var losses = initialLoss + (DelayedCombatValue.WillLeave(attacker, departure.Action, self)
                ? attacker.GetEffectiveToughness() : 0);
            if (attacker != source && departure.Subjects.Any(operand => operand is Affected.ThisObject)
                && DelayedCombatValue.WillLeave(source, departure.Action, self))
                losses += source.GetEffectiveToughness();
            return benefit > losses;
        }
    }
}
