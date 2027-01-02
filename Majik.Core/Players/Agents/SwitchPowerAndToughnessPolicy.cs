using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>Forecasts the layer 7d result from the live pair (CR 613.4d, 704.5f–g).</summary>
internal static class SwitchPowerAndToughnessPolicy
{
    internal static EffectDef.SwitchPowerAndToughness? Find(EffectDef? effect)
    {
        if (effect is EffectDef.SwitchPowerAndToughness change) return change;
        if (effect is EffectDef.Sequence sequence)
            for (var i = 0; i < sequence.Steps.Count; i++)
                if (Find(sequence.Steps[i]) is { } found) return found;
        return null;
    }

    internal static double TargetValue(GameContext game, Permanent creature, bool beforeAttacks = false)
    {
        if (!creature.IsPresentOnBattlefield || !creature.IsEffectivelyCreature()
            || creature.Controller is not { } controller) return 0;
        var power = creature.GetEffectivePower();
        var toughness = creature.GetEffectiveToughness();
        if (power == toughness) return 0;

        var opposing = ContextOpponents.AreOpposed(game.Self, controller);
        var sign = opposing ? -1 : 1;
        var indestructible = CombatAbilities.HasIndestructible(creature);
        var marked = creature.MarkedDamage;
        var value = Math.Max(5, SacrificeTradePolicy.Value(creature));
        if (power <= 0 || !indestructible && power <= marked)
            return opposing ? value : -value;

        if (game.Combat is { CombatDamageDealt: false } combat && combat.IsAttackingOrBlocking(creature))
        {
            var rivals = combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature)).ToArray();
            if (rivals.Length > 0)
            {
                var damage = rivals.Sum(other => Math.Max(0, other.GetEffectivePower()));
                var survival = indestructible || damage == 0 ? 0
                    : (Convert.ToInt32(power > marked + damage) - Convert.ToInt32(toughness > marked + damage)) * value;
                var hits = rivals.Sum(other => Math.Max(1, other.GetEffectiveToughness() - other.MarkedDamage));
                var traded = Convert.ToInt32(toughness >= hits) - Convert.ToInt32(power >= hits);
                return sign * (survival + traded * value);
            }

            if (combat.BlockersDeclared && !combat.IsBlocked(creature) && combat.DefenderOf(creature) is Player defender)
            {
                if (opposing && !ContextOpponents.AreOpposed(game.Self, defender)) return power - toughness;
                if (!opposing && ContextOpponents.AreOpposed(game.Self, defender))
                    return TurnChangeWorth.UnblockedDefeats(game, creature, toughness)
                        && !TurnChangeWorth.UnblockedDefeats(game, creature, power) ? SacrificeGain.Win : toughness - power;
            }
        }

        if (!beforeAttacks || opposing || game.Self != game.ActivePlayer || !game.CanPrepareForCombat || creature.IsTapped
            || !BlockLegality.CanAttackAfterUntap(creature, creature.ActiveEffects)) return 0;
        return game.Opponents.Any(opponent => !opponent.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Any(blocker => BlockLegality.CanBlock(blocker, creature, creature.ActiveEffects)))
            ? toughness - power : 0;
    }

    internal static double Gain(GameContext game, ICard source, EffectDef.SwitchPowerAndToughness change,
        IReadOnlyList<TargetSpec> specs, bool spell, bool beforeAttacks) => change.Who switch
    {
        Affected.ThisObject when source is Permanent self => TargetValue(game, self, beforeAttacks),
        Affected.Each group => game.AllPlayers.Sum(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(permanent => group.Includes(permanent, game.Self, source as Permanent))
            .Sum(permanent => TargetValue(game, permanent, beforeAttacks))),
        Affected.Target target when (uint)target.Slot < specs.Count => WorthCandidates(game, specs[target.Slot],
            TargetEvaluator.Candidates(specs[target.Slot], game, new TargetChooser(game.Self, source, SourceIsSpell: spell)),
            beforeAttacks),
        _ => 0,
    };

    internal static double WorthCandidates(GameContext game, TargetSpec spec, IEnumerable<object> candidates, bool beforeAttacks)
    {
        var worths = candidates.OfType<Permanent>().Select(permanent => TargetValue(game, permanent, beforeAttacks));
        if (spec.Max == 1 && spec.Min == 1) return worths.DefaultIfEmpty(double.NegativeInfinity).Max();
        if (spec.Max == int.MaxValue && spec.Min == 0) return worths.Sum(worth => Math.Max(0, worth));
        return worths.OrderDescending().Take(spec.Max).Where((worth, index) => index < spec.Min || worth > 0).Sum();
    }

    internal static bool WaitsToActivate(GameContext game, ActivatedAbility ability, ActivatedAbilityDef frame,
        EffectDef.SwitchPowerAndToughness change)
    {
        // A second switch on the stack would often undo the first one before either changes the observed pair.
        if (game.Stack.ObjectsTopFirst.Any(item => item is ActivatedAbility waiting && waiting.Source == ability.Source
            && waiting.Definition is ActivatedAbilityDef other && Find(other.Effect) is not null)) return true;
        var price = frame.Costs.Sum(cost => cost switch
        {
            CostDef.Discard or CostDef.DiscardSelf => 4,
            CostDef.Mana mana => 0.25 * ManaCost.Parse(mana.Cost).CheapestTotal,
            _ => 0,
        });
        return ability.Source is not ICard source || Gain(game, source, change, frame.Targets, spell: false,
            beforeAttacks: frame.Timing != TimingDef.AnyTime) <= price;
    }

    internal static bool Cantrip(EffectDef? effect) =>
        effect is EffectDef.Sequence sequence && sequence.Steps.Any(step => step is EffectDef.Draw);
}
