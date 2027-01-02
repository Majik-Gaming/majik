using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.Players.Agents;

/// <summary>How both bots value control changes (CR 613.1b). A permanent grant is a change to both boards.
/// A grant until end of turn must buy combat damage or a payment before cleanup (CR 514.2).</summary>
public static partial class BorrowedCreaturePolicy
{
    internal static EffectDef.GainControl? ControlOf(EffectDef? effect)
    {
        if (effect is EffectDef.GainControl { Recipient: Drawers.You } gain) return gain;
        if (effect is EffectDef.MayPay payment) return ControlOf(payment.Then);
        if (effect is EffectDef.Sequence sequence)
            for (var i = 0; i < sequence.Steps.Count; i++)
                if (ControlOf(sequence.Steps[i]) is { } found) return found;
        return null;
    }

    /// <summary>Whether a spell that takes a permanent has a worthwhile legal target.</summary>
    public static bool WorthCasting(GameContext game, ICard card, SpellDefinition definition)
    {
        if (definition.Effect is not { } effect) return true;
        if (TradeSlot(effect) is { } swap && (uint)swap < (uint)definition.TargetRequests.Count)
            return CanTrade(effect, game, card, definition.TargetRequests[swap].Spec);
        if (GiftOf(effect) is { } gift)
            return GiftGain(gift, effect, game, card, definition.TargetRequests.Select(request => request.Spec).ToArray(),
                spell: true) > 0;
        if (GroupControlOf(effect) is { } control) return GroupGain(control, effect, game, card) > 0;
        if (ControlOf(effect)?.TargetSlot is not { } slot || (uint)slot >= (uint)definition.TargetRequests.Count)
            return true;
        var spec = definition.TargetRequests[slot].Spec;
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
        return TargetEvaluator.AnyCandidate(spec, TargetEvaluator.Pool(spec, game, chooser), chooser,
            candidate => WorthNow(candidate, game, effect) > 0);
    }

    internal static int WorthNow(object candidate, GameContext game, EffectDef effect) =>
        ControlOf(effect)?.Duration == DurationDef.UntilEndOfTurn
            && (game.ActivePlayer != game.Self || !game.CanPrepareForCombat)
            ? 0 : Worth(candidate, game.Self, effect);

    internal static int ResolutionGain(EffectDef effect, EffectDef.GainControl control, EffectContext context)
    {
        if (control.Duration is DurationDef.Conditional conditional
            && conditional.Conditions.Any(term => term.Object == DurationObject.Source)
            && (context.CurrentSource is not Permanent { IsPresentOnBattlefield: true } source
                || conditional.Conditions.Any(term => term is { Object: DurationObject.Source, State: DurationState.ControlledByYou }
                    && source.Controller != context.Controller))) return 0;
        if (context.Resolution.Game?.AsSeenBy(context.Controller) is not { } game) return 0;
        var best = 0;
        foreach (var target in control.Who.Resolve(context))
            best = Math.Max(best, WorthNow(target, game, effect));
        return best;
    }

    /// <summary>The gain after giving up the activation's mana and permanents. Null for other abilities.</summary>
    public static int? ActivationGain(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent source } activation)
            return null;
        var gift = GiftOf(frame.Effect);
        var slot = ControlOf(frame.Effect)?.TargetSlot;
        var group = GroupControlOf(frame.Effect);
        if (gift is null && group is null && (slot is not { } own || (uint)own >= (uint)frame.Targets.Count)) return null;
        if (SourceActionActivation.IsPending(activation, source, game)) return 0;

        var best = gift is { } named
            ? GiftGain(named, frame.Effect, game, source, frame.Targets, spell: false)
            : group is not null ? GroupGain(group, frame.Effect, game, source)
            : BestTarget(frame.Targets[slot!.Value], game, source, frame.Effect).Value;
        if (best <= 0) return 0;
        foreach (var cost in ability.Costs)
        {
            if (cost is SacrificeSelfCost) best -= SacrificeTradePolicy.CostOfGivingUp(source);
            if (cost is ISacrificeChoiceCost sacrifice)
                best -= sacrifice.EligiblePermanents(game.Self).Select(SacrificeTradePolicy.CostOfGivingUp)
                    .Order().Take(sacrifice.SacrificeCount).Sum();
        }
        foreach (var mana in frame.Costs.OfType<CostDef.Mana>())
            best -= 2 * ValueObjects.ManaCost.Parse(mana.Cost).CheapestTotal;
        return best;
    }

    internal static (int Value, object? Aim) BestTarget(TargetSpec spec, GameContext game, ICard source, EffectDef effect)
    {
        var best = (Value: 0, Aim: (object?)null);
        foreach (var candidate in TargetEvaluator.Candidates(spec, game, new TargetChooser(game.Self, source)))
        {
            var value = WorthNow(candidate, game, effect);
            if (value > best.Value) best = (value, candidate);
        }
        return best;
    }

    /// <summary>The power <paramref name="candidate"/> adds to the attack, itself or by not blocking, and 0 when it adds none;
    /// negative for one that is not an opponent's.</summary>
    public static int Worth(object candidate, Player self, EffectDef effect)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(effect);
        if (candidate is not Permanent { Controller: { } holder } creature || ReferenceEquals(holder, self)
            || self.Game?.AreOpponents(self.Id, holder.Id) == false) return -100;
        if (!creature.IsPresentOnBattlefield) return 0;
        if (ControlOf(effect) is { Duration: var duration } && duration != DurationDef.UntilEndOfTurn)
        {
            if (duration is DurationDef.Conditional conditional
                && conditional.Conditions.Any(term => term is { Object: DurationObject.Affected, State: DurationState.Enchanted })
                && !BoundDuration.IsEnchanted(creature)) return 0;
            var asset = Math.Max(1, SacrificeTradePolicy.GiveUpValue(creature));
            return duration is DurationDef.Conditional ? asset : 2 * asset;
        }
        var effects = self.Game?.Services.Effects;
        var added = 0;
        // The riders are read only for a permanent that could attack: most candidates of a full table could not.
        if (Attacks(creature, self, effects))
        {
            var untaps = false;
            var haste = CombatAbilities.HasHaste(creature);
            var power = 0;
            var instruction = effect is EffectDef.MayPay { Then: { } paid } ? paid : effect;
            var named = ControlOf(instruction) is { Duration: var ends, Who: var who } && ends == DurationDef.UntilEndOfTurn
                ? who : null;
            if (named is not null) ReadRiders(instruction, named, ref untaps, ref haste, ref power);
            if (haste && (!creature.IsTapped || untaps && creature.Counters.Count(CounterType.Stun) == 0))
                added = Math.Max(0, creature.CombatDamagePower() + power);
        }
        var treasures = 0;
        if (added > 0 && GrantsHitTreasures(effect))
        {
            if (CombatAbilities.HasDoubleStrike(creature)) added *= 2;
            treasures = added;
        }
        // In a trade the attackers this blocker could have stopped also change sides (CR 611.2c).
        if (!creature.IsTapped && TradeSlot(effect) is null)
        {
            var stopped = 0;
            foreach (var card in self.Zones.Battlefield.CardsView)
                if (card is Permanent attacker && attacker.CombatDamagePower() > stopped
                    && CombatDeclarationRules.AttackerReason(attacker, self, effects) is null
                    && BlockLegality.CanBlock(creature, attacker, effects))
                    stopped = attacker.CombatDamagePower();
            added += stopped;
        }
        var payment = creature.IsEffectivelyCreature() ? SacrificeOutlet(creature, self) : 0;
        return Math.Max(payment, added == 0 ? 0 : added * 10 + treasures * 5 + Math.Max(0, creature.GetEffectiveToughness()));
    }

    private static int SacrificeOutlet(Permanent target, Player self)
    {
        foreach (var card in self.Zones.Battlefield.CardsView)
            if (card is Permanent source)
                for (var i = 0; i < source.Abilities.Count; i++)
                    if (source.Abilities[i] is ActivatedAbility
                            { Definition: ActivatedAbilityDef { Targets.Count: 0, Costs: [CostDef.Sacrifice { Count: 1, Group: null } sacrifice] } }
                        && LiveDefinition.Matches(sacrifice.Filter, new LiveScope(source, self, source.ActiveEffects)
                            { CostSource = source }, target))
                        return SacrificeTradePolicy.GiveUpValue(target);
        return 0;
    }

    // A paragraph can group the borrow and its riders beside a separate instruction and target.
    private static void ReadRiders(EffectDef effect, Affected who, ref bool untaps, ref bool haste, ref int power)
    {
        if (effect is EffectDef.Sequence sequence)
        {
            for (var i = 0; i < sequence.Steps.Count; i++) ReadRiders(sequence.Steps[i], who, ref untaps, ref haste, ref power);
        }
        else if (effect is EffectDef.Untap untap && SameSubjects(untap.Who, who))
            untaps = true;
        else if (effect is EffectDef.GrantKeywords grant && grant.Duration == DurationDef.UntilEndOfTurn
            && SameSubjects(grant.Who, who))
            haste |= grant.Keywords.Any(keyword => keyword.Name == "Haste");
        else if (TurnChangeRows.Of(effect, anySlot: true) is { } change && SameSubjects(change.Who, who))
        {
            haste |= change.Keywords.Contains("Haste", StringComparer.Ordinal);
            power += change.Power;
        }
    }

    private static bool SameSubjects(Affected first, Affected second) => first == second
        || first is Affected.Target a && second is Affected.Target b && a.Slot == b.Slot;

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
