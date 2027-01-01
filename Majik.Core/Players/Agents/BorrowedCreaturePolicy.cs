using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.Players.Agents;

/// <summary>What both bots gain from an opposing creature taken until end of turn (CR 514.2): its own attack, or the block it
/// can no longer make. One that gives neither is not worth the card.</summary>
public static class BorrowedCreaturePolicy
{
    /// <summary>Whether the spell has a creature worth taking now, with a combat of this turn still ahead.</summary>
    internal static bool HasAim(GameContext game, ICard card, TargetSpec spec, EffectDef effect)
    {
        var self = game.Self;
        if (game.ActivePlayer != self || !game.CanPrepareForCombat) return false;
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
        var steps = effect is EffectDef.Sequence sequence ? sequence.Steps : default;
        var slot = effect.DescribeBorrowedTarget();
        var untaps = false;
        var haste = CombatAbilities.HasHaste(creature);
        var power = 0;
        foreach (var step in steps)
        {
            if (step is EffectDef.Untap { Who: Affected.Target target } && target.Slot == slot) untaps = true;
            if (TurnChangeRows.Of(step, anySlot: true) is not { Who: Affected.Target changed } change || changed.Slot != slot)
                continue;
            haste |= change.Keywords.Contains("Haste", StringComparer.Ordinal);
            power += change.Power;
        }
        var untapped = !creature.IsTapped || untaps && creature.Counters.Count(CounterType.Stun) == 0;
        var added = untapped && haste && Attacks(creature, self, effects)
            ? Math.Max(0, creature.CombatDamagePower() + power) : 0;
        var treasures = 0;
        if (added > 0 && GrantsHitTreasures(effect))
        {
            if (CombatAbilities.HasDoubleStrike(creature)) added *= 2;
            treasures = added;
        }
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
        return added == 0 ? 0 : added * 10 + treasures * 5 + Math.Max(0, creature.GetEffectiveToughness());
    }

    // CR 702.122a. The Vehicle can become a creature before attackers if its new controller can pay crew.
    private static bool Attacks(Permanent permanent, Player self, Effects.ContinuousEffectsService? effects)
    {
        if (permanent.IsEffectivelyCreature())
            return BlockLegality.CanAttackAfterUntap(permanent, effects, withHaste: true);
        if (!CurrentCharacteristics.HasSubtype(permanent, CardSubtype.Vehicle)
            || !BlockLegality.CanAttackAfterUntap(permanent, effects, withHaste: true, asCreature: true)) return false;
        foreach (var ability in permanent.Abilities)
            if (ability is ActivatedAbility { Label: { } label } activated && label.StartsWith("Crew ", StringComparison.Ordinal)
                && activated.Costs is [TapCreaturesWithTotalPowerCost cost] && cost.CanPay(self)) return true;
        return false;
    }

    // The quote makes one Treasure per point actually dealt to a player. This estimate uses the same
    // potential attack damage as the borrow decision. Tapped Treasures are worth less than immediate damage.
    private static bool GrantsHitTreasures(EffectDef effect)
    {
        if (effect is not EffectDef.Sequence sequence || effect.DescribeBorrowedTarget() is not { } slot) return false;
        foreach (var step in sequence.Steps)
            if (step is EffectDef.GrantQuotedThisTurn
                {
                    Who: Affected.Target { Slot: var target },
                    Ability: TriggeredAbilityDef
                    {
                        When: TriggerDef.CombatDamageSelf,
                        Effect: EffectDef.CreatePredefinedTokens { Count: QuantityDef.TriggeringCombatDamage, Token: var token },
                    },
                } && target == slot && token == PredefinedToken.Treasure)
                return true;
        return false;
    }

}
