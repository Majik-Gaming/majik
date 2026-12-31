using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Use visible power, toughness, counters and combat roles for resolving counter choices.</summary>
internal static class CounterActionPolicy
{
    internal sealed class Choices(IReadOnlyList<Permanent> options, int count, bool blight) : IReadOnlyList<ICard>
    {
        public int Count => options.Count;
        public ICard this[int index] => options[index];
        public IEnumerator<ICard> GetEnumerator() => options.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        internal Permanent Best() => blight ? options.MinBy(creature => BlightLoss(creature, count))!
            : options.MaxBy(BenefitsFromGrowth)!;
    }

    internal sealed record EndureChoice(Permanent Permanent, int Count, string Question)
        : DecisionContext(DecisionReason.May, Question);

    internal static bool PutCounters(Player player, EndureChoice choice)
    {
        var permanent = choice.Permanent;
        if (!permanent.IsEffectivelyCreature() || permanent.GetEffectiveToughness() <= permanent.MarkedDamage)
            return false;
        if (CombatStatus.Of(player)?.IsAttacking(permanent) == true)
            return BenefitsFromGrowth(permanent) > 0;
        if (!permanent.IsTapped && (permanent.HasEffectiveKeyword("Lifelink") || permanent.HasEffectiveKeyword("Flying")))
            return true;
        return !SacrificeChoice.Controlled(player).Creatures().Any(card => card != permanent && !card.IsTapped
            && card.GetEffectiveToughness() >= choice.Count) ? false : BenefitsFromGrowth(permanent) >= 5;
    }

    internal static int GrowthValue(int count) => 1 + Math.Min(6, count * 2);

    private static int BenefitsFromGrowth(Permanent permanent) =>
        (permanent.HasEffectiveKeyword("Flying") || permanent.HasEffectiveKeyword("Menace") ? 5 : 0)
        + (permanent.HasEffectiveKeyword("Lifelink") ? 4 : 0)
        + (permanent.HasEffectiveKeyword("Double strike") ? 4 : 0)
        + (permanent.IsTapped ? 0 : 2);

    internal static double BlightLoss(Permanent creature, int count)
    {
        var toughness = creature.GetEffectiveToughness();
        var margin = toughness - (CombatAbilities.HasIndestructible(creature) ? 0 : creature.MarkedDamage);
        if (margin <= 0) return 0;
        var power = creature.GetEffectivePower();
        var absorbed = Math.Min(count, creature.Counters.Count(CounterType.PlusOnePlusOne));
        return margin <= count
            ? 2 + (creature.IsToken ? 0 : 2) + Math.Max(0, power) / 2.0 + toughness / 2.0 + BenefitsFromGrowth(creature) / 4.0
            // What is left counts: the power that goes, and how much of the toughness.
            : Math.Clamp(power, 0, count) * 0.7 + count * (double)count / margin - absorbed * 0.35
                + BenefitsFromGrowth(creature) / 5.0;
    }
}
