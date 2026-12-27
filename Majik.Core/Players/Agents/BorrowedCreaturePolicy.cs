using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>What both bots gain from an opposing creature taken until end of turn (CR 514.2): its own attack, or the block it
/// can no longer make. One that gives neither is not worth the card.</summary>
public static class BorrowedCreaturePolicy
{
    /// <summary>Whether the spell has a creature worth taking now, with this turn's attack still ahead.</summary>
    internal static bool HasAim(GameContext game, ICard card, TargetSpec spec, EffectDef effect)
    {
        var self = game.Self;
        if (game.ActivePlayer != self
            || game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.BeginningOfCombat)) return false;
        var chooser = new TargetChooser(self, card, SourceIsSpell: true);
        return TargetEvaluator.AnyCandidate(spec, TargetEvaluator.Pool(spec, game, chooser), chooser,
            candidate => Worth(candidate, self, effect) > 0);
    }

    /// <summary>The power <paramref name="candidate"/> adds to the attack, itself or by not blocking, and 0 when it adds none;
    /// negative for one that is not an opponent's.</summary>
    public static int Worth(object candidate, Player self, EffectDef effect)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(effect);
        if (candidate is not Permanent { Controller: { } holder } creature || ReferenceEquals(holder, self)
            || self.Game?.AreOpponents(self.Id, holder.Id) == false) return -100;
        var effects = self.Game?.Services.Effects;
        var added = Attacks(creature, effects) ? Math.Max(0, creature.CombatDamagePower() + PowerGiven(effect)) : 0;
        if (!creature.IsTapped)
        {
            var stopped = 0;
            foreach (var card in self.Zones.Battlefield.CardsView)
                if (card is Permanent attacker && attacker.CombatDamagePower() > stopped
                    && CombatDeclarationRules.AttackerReason(attacker, self, effects) is null
                    && BlockLegality.CanBlock(creature, attacker, effects))
                    stopped = attacker.CombatDamagePower();
            added += stopped;
        }
        return added == 0 ? 0 : added * 10 + Math.Max(0, creature.GetEffectiveToughness());
    }

    // It will be untapped, unless a stun counter goes instead (CR 122.1d), and have haste.
    private static bool Attacks(Permanent creature, Effects.ContinuousEffectsService? effects) =>
        BlockLegality.CanEverAttack(creature, effects)
        && !(creature.IsTapped && creature.Counters.Count(CounterType.Stun) > 0);

    // X is not announced yet, so it counts as nothing.
    private static int PowerGiven(EffectDef effect) => effect switch
    {
        EffectDef.Sequence sequence => sequence.Steps.Sum(PowerGiven),
        EffectDef.ModifyPt change => change.Power.Printed ?? 0,
        _ => 0,
    };
}
