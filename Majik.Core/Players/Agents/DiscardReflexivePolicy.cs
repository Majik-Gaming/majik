using System.Collections;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Value a loot and the later trigger together, from the bot's own hand and the public board (CR 603.12).
/// The same estimate is used after the draw, when the discard is chosen.</summary>
internal static class DiscardReflexivePolicy
{
    internal sealed class Choices(IReadOnlyList<ICard> cards, ActionResultCondition condition, int reward) : IReadOnlyList<ICard>
    {
        internal ActionResultCondition Condition { get; } = condition;
        internal int Reward { get; } = reward;
        public int Count => cards.Count;
        public ICard this[int index] => cards[index];
        public IEnumerator<ICard> GetEnumerator() => cards.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility
            {
                Source: ICard source, Definition: ActivatedAbilityDef
                {
                    Effect: EffectDef.Sequence
                    {
                        Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draw }, EffectDef.WhenYouDo reflexive],
                    },
                },
            } || NamedCounterTargetPolicy.MarkerAt(reflexive.Then.Effect, 0) is null) return null;
        var player = game.Self;
        if (draw.Value >= player.Zones.Library.Count) return false;
        var reward = Reward(reflexive, game, player, source);
        var estimate = Choose(player, new Choices(player.Zones.Hand.CardsView, reflexive.Condition, reward));
        return estimate.Pick is null || estimate.Cost < 4 || estimate.Reward >= estimate.Cost;
    }

    internal static int Reward(EffectDef.WhenYouDo reflexive, GameContext game, Player player, ICard source)
    {
        if (reflexive.Then.Targets is not [var target]
            || NamedCounterTargetPolicy.MarkerAt(reflexive.Then.Effect, 0) is not { } put) return 0;
        var best = 0;
        foreach (var candidate in TargetEvaluator.Candidates(target, game, new TargetChooser(player, source)))
            best = Math.Max(best, NamedCounterTargetPolicy.Value(candidate, put.Count, put.Counter, player));
        return best;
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

        foreach (var card in choices)
        {
            if (IsLand(card))
            {
                firstLand ??= card;
                landsHeld++;
                continue;
            }
            var manaValue = CurrentCharacteristics.ManaValue(card);
            var cost = manaValue > landInPlay + 2 ? 2 : manaValue >= landInPlay + 1 ? 3 : 4;
            var reward = choices.Reward > 0 && choices.Condition.MatchesFromHand(card, player) ? choices.Reward : 0;
            if (bestSpell is not null && cost - reward >= spellCost - spellReward) continue;
            bestSpell = card;
            spellCost = cost;
            spellReward = reward;
        }

        if (firstLand is null) return (bestSpell, spellCost, spellReward);
        var landCost = landsHeld + landInPlay > 5 ? 1 : 5;
        var landReward = choices.Reward > 0 && choices.Condition.MatchesFromHand(firstLand, player) ? choices.Reward : 0;
        return bestSpell is not null && spellCost - spellReward < landCost - landReward
            ? (bestSpell, spellCost, spellReward) : (firstLand, landCost, landReward);
    }

    private static bool IsLand(ICard card) => CurrentCharacteristics.HasType(card, CardType.Land);
}
