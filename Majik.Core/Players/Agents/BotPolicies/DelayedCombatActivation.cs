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
        if (HostAttackGain(game, ability) is { } hostGain) return hostGain > 0;
        var opensCombat = restrictionRider is not null;
        delay ??= restrictionRider;
        if (delay is not { Action: TokenFateAction.Destroy, Timing: TokenFateTiming.EndOfCombat }) return true;

        if (game.CurrentPhase is StepStateType.EndOfCombat) return false;
        var layers = self.Game?.Services.Effects;
        if (ActivationTargetPreview.Single(activated, game, layers) is not { } request) return false;
        return request.LegalCandidates.OfType<Permanent>().Any(target => opensCombat
            ? AttackGain(game, source, target, delay, initialLoss: 0) > 0
            : ContextOpponents.AreOpposed(self, target.Controller)
                && DelayedCombatValue.WillLeave(target, delay.Action, self)
                && !SacrificeSituation.IsDoomed(target)
                && self.Game?.Services.Triggers.AnyDelayed((target, self), static (waiting, at, _) =>
                    waiting.Program is TriggerProgram.DelayedActionProgram
                        { Action: TokenFateAction.Destroy, Timing: TokenFateTiming.EndOfCombat }
                    && waiting.Controller == at.self && waiting.About.Names(at.target)) != true);
    }

    /// <summary>What an Equipment that is given up so its host can't be blocked is worth, the host's own end included; null
    /// for any other ability.</summary>
    internal static int? HostAttackGain(GameContext game, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            {
                Source: Permanent source,
                Definition: ActivatedAbilityDef
                {
                    Effect: EffectDef.Instructions
                    {
                        Steps: [EffectDef.RestrictCombat, EffectDef.DelayedObjectAction
                            {
                                Action: TokenFateAction.Sacrifice, Timing: TokenFateTiming.NextEndStep,
                                Subjects: [Affected.AttachedHost],
                            } departure],
                    },
                },
            }) return null;
        return source.AttachedTo is Permanent host
            ? AttackGain(game, source, host, departure, SacrificeTradePolicy.GiveUpValue(source)) : 0;
    }

    // What is given up counts as a card, not as its toughness: a few points of damage buy it only when they win.
    private static int AttackGain(GameContext game, Permanent source, Permanent attacker,
        EffectDef.DelayedObjectAction departure, int initialLoss)
    {
        var benefit = TurnChangeWorth.Unblockable(game, attacker);
        if (benefit <= 0) return 0;
        if (TurnChangeWorth.UnblockedDefeats(game, attacker, benefit)) return SacrificeGain.Win;
        var losses = initialLoss + Loss(attacker);
        if (attacker != source && departure.Subjects.Any(operand => operand is Affected.ThisObject)) losses += Loss(source);
        return benefit - losses;

        int Loss(Permanent permanent) =>
            DelayedCombatValue.WillLeave(permanent, departure.Action, game.Self) && !SacrificeSituation.IsDoomed(permanent)
                ? SacrificeTradePolicy.GiveUpValue(permanent) : 0;
    }
}
