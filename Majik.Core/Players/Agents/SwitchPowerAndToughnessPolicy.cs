using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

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
        IReadOnlyList<TargetSpec> specs, bool spell, bool beforeAttacks)
    {
        if (change.Who.TargetSlot is { } slot && (uint)slot < specs.Count)
        {
            var spec = specs[slot];
            var chooser = new TargetChooser(game.Self, source, SourceIsSpell: spell);
            return WorthCandidates(game, spec, TargetEvaluator.Candidates(spec, game, chooser), beforeAttacks);
        }
        if (change.Who.FromSource(source) is { } self) return TargetValue(game, self, beforeAttacks);
        if (change.Who is not Affected.Each group) return 0;
        double gain = 0;
        foreach (var seat in game.AllPlayers)
            foreach (var card in seat.Zones.Battlefield.CardsView)
                if (card is Permanent permanent && group.Includes(permanent, game.Self, source as Permanent))
                    gain += TargetValue(game, permanent, beforeAttacks);
        return gain;
    }

    internal static double WorthCandidates(GameContext game, TargetSpec spec, IEnumerable<object> candidates, bool beforeAttacks)
    {
        var worths = candidates.OfType<Permanent>().Select(permanent => TargetValue(game, permanent, beforeAttacks));
        if (spec.Max == 1 && spec.Min == 1) return worths.DefaultIfEmpty(double.NegativeInfinity).Max();
        if (spec.Max == int.MaxValue && spec.Min == 0) return worths.Sum(worth => Math.Max(0, worth));
        return worths.OrderDescending().Take(spec.Max).Where((worth, index) => index < spec.Min || worth > 0).Sum();
    }

    // Let our switch resolve before judging the live pair again. Two switches would cancel (CR 613.4d).
    internal static bool Pending(GameContext game)
    {
        foreach (var item in game.Stack.ObjectsTopFirst)
        {
            if (item.Controller != game.Self) continue;
            var effect = ChosenSourceShieldWorth.EffectOf(item, game);
            if (Find(effect) is not null) return true;
            if (effect is not EffectDef.Modal modal || item is not Spells.Spell { Program: { } program }) continue;
            foreach (var mode in program.Modes)
                if ((uint)mode < modal.Modes.Count && Find(modal.Modes[mode].Effect) is not null)
                    return true;
        }
        return false;
    }

    internal static int? ActivationGain(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame } || Find(frame.Effect) is not { } change)
            return null;
        if (ability.Source is not Permanent source || Pending(game)) return 0;
        double price = 0;
        foreach (var cost in frame.Costs)
        {
            price += cost.PointsGivenUp(source);
            if (cost.ResolutionPrice().Mana is { } mana) price += 0.25 * mana.CheapestTotal;
        }
        var gain = Gain(game, source, change, frame.Targets, spell: false,
            beforeAttacks: frame.Timing != TimingDef.AnyTime);
        return (int)Math.Ceiling(Math.Max(0, gain - price));
    }

    internal static bool Cantrip(EffectDef? effect) =>
        effect is EffectDef.Sequence sequence && sequence.Steps.Any(step => step is EffectDef.Draw);
}
