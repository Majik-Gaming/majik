using System.Collections;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Choose the discard and the later trigger together, from the bot's own hand and the public board (CR 603.12).</summary>
internal static class DiscardReflexivePolicy
{
    /// <summary>What the trigger is worth, and the least mana value of a discarded card that earns it.</summary>
    internal readonly record struct Gain(int Value, int LeastManaValue = 0);

    internal sealed class Choices(IReadOnlyList<ICard> cards, ActionResultCondition condition, Gain reward) : IReadOnlyList<ICard>
    {
        internal int RewardFor(ICard card, int manaValue, Player player) =>
            reward.Value > 0 && manaValue >= reward.LeastManaValue && condition.MatchesFromHand(card, player) ? reward.Value : 0;

        public int Count => cards.Count;
        public ICard this[int index] => cards[index];
        public IEnumerator<ICard> GetEnumerator() => cards.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Whether to activate a loot whose discard can put named counters on a target; null for every other ability.
    /// The loot is worth it without the trigger: the least useful of the cards goes, as with a plain loot.</summary>
    internal static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef
                {
                    Effect: EffectDef.Sequence
                    {
                        Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draw }, EffectDef.WhenYouDo reflexive],
                    },
                },
            } || NamedCounterTargetPolicy.MarkerAt(reflexive.Then.Effect, 0) is null) return null;
        return draw.Value < game.Self.Zones.Library.Count;
    }

    internal static Gain Reward(EffectDef.WhenYouDo reflexive, GameContext game, Player player, ICard source)
    {
        if (reflexive.Then.Targets is not [var target]) return default;
        var marker = NamedCounterTargetPolicy.MarkerAt(reflexive.Then.Effect, 0);
        var best = default(Gain);
        foreach (var candidate in TargetEvaluator.Candidates(target, game, new TargetChooser(player, source)))
        {
            var value = marker is not null
                ? new Gain(NamedCounterTargetPolicy.Value(candidate, marker.Count, marker.Counter, player))
                : RewardOf(reflexive.Then.Effect, candidate, player);
            if (value.Value > best.Value || value.Value == best.Value && value.LeastManaValue < best.LeastManaValue) best = value;
        }
        return best;
    }

    private static Gain RewardOf(EffectDef effect, object candidate, Player player)
    {
        if (candidate is Permanent permanent && permanent.Controller is { } controller)
        {
            if (controller == player && effect is EffectDef.PutCounters put)
                return new Gain(CounterWords.HolderValue(permanent, put.Counter) > 0 ? 2 : 0);
            if (!ContextOpponents.AreOpposed(player, controller) || effect is not EffectDef.DealDamage damage)
                return default;

            var lethal = permanent.IsEffectivelyCreature() && !CombatAbilities.HasIndestructible(permanent)
                ? permanent.GetEffectiveToughness() - permanent.MarkedDamage : int.MaxValue;
            if (CurrentCharacteristics.HasType(permanent, CardType.Planeswalker))
                lethal = Math.Min(lethal, permanent.Counters.Count(CounterType.Loyalty));
            // The discarded card sets a variable amount, so only one of enough mana value kills.
            if (damage.Amount is QuantityDef.DiscardedCardManaValue)
                return lethal < int.MaxValue ? new Gain(5, lethal) : default;
            return new Gain(damage.Amount is QuantityDef.Fixed amount && amount.Value >= lethal ? 5 : 0);
        }
        return new Gain(candidate is Player opponent && ContextOpponents.AreOpposed(player, opponent)
            && effect is EffectDef.MillTarget ? 2 : 0);
    }

    internal static ICard? Pick(Player player, Choices choices, bool optional)
    {
        var estimate = Choose(player, choices);
        return optional && estimate.Reward <= estimate.Cost ? null : estimate.Pick;
    }

    private static (ICard? Pick, int Cost, int Reward) Choose(Player player, Choices choices)
    {
        var landInPlay = player.Zones.Battlefield.GetCards().Count(IsLand);
        var landsHeld = 0;
        ICard? firstLand = null;
        ICard? bestSpell = null;
        var spellCost = int.MaxValue;
        var spellReward = 0;

        for (var i = 0; i < choices.Count; i++)
        {
            var card = choices[i];
            if (IsLand(card))
            {
                firstLand ??= card;
                landsHeld++;
                continue;
            }
            var manaValue = CurrentCharacteristics.ManaValue(card);
            var cost = manaValue > landInPlay + 2 ? 2 : manaValue >= landInPlay + 1 ? 3 : 4;
            var reward = choices.RewardFor(card, manaValue, player);
            if (bestSpell is not null && cost - reward >= spellCost - spellReward) continue;
            bestSpell = card;
            spellCost = cost;
            spellReward = reward;
        }

        if (firstLand is null) return (bestSpell, spellCost, spellReward);
        var landCost = landsHeld + landInPlay > 5 ? 1 : 5;
        var landReward = choices.RewardFor(firstLand, manaValue: 0, player);
        return bestSpell is not null && spellCost - spellReward < landCost - landReward
            ? (bestSpell, spellCost, spellReward) : (firstLand, landCost, landReward);
    }

    private static bool IsLand(ICard card) => CurrentCharacteristics.HasType(card, CardType.Land);
}
