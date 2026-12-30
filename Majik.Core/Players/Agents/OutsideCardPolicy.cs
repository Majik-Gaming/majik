using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Which card a bot takes from outside the game (CR 400.11b): the one that helps soonest. A land it is short of comes
/// first, then a card it can pay for now, then one whose colours its lands make and that its next land drop pays for.
/// Among equals the sideboard's own order stands: a deck lists first what it would rather have.
/// </summary>
internal static class OutsideCardPolicy
{
    // With fewer lands than this and none in hand, the next land is worth more than a spell.
    private const int ShortOfLands = 3;

    internal static ICard Choose(Player chooser, IReadOnlyList<ICard> candidates)
    {
        var lands = 0;
        var colors = new HashSet<ManaColor>();
        foreach (var card in chooser.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent permanent || !CurrentCharacteristics.HasType(permanent, CardType.Land)) continue;
            lands++;
            foreach (var ability in EffectiveManaAbilities.For(permanent, chooser.Game?.Services.Effects, chooser))
                AddColors(ability.ManaGenerated, colors);
        }

        var wantsLand = lands < ShortOfLands && !chooser.Zones.Hand.CardsView.Any(card => CurrentCharacteristics.HasType(card, CardType.Land));
        var best = candidates[0];
        var bestRank = -1;
        foreach (var card in candidates)
        {
            var rank = Rank(chooser, card, wantsLand, lands, colors);
            if (rank > bestRank) (best, bestRank) = (card, rank);
        }

        return best;
    }

    private static int Rank(Player chooser, ICard card, bool wantsLand, int lands, HashSet<ManaColor> colors)
    {
        if (CurrentCharacteristics.HasType(card, CardType.Land)) return wantsLand ? 4 : 0;
        // CR 202.1b — a card with no mana cost cannot be cast for one.
        if (card is not Card { ManaCost.Length: > 0 } spell) return 1;
        // An X of 0 does nothing for these: it must be able to pay for one.
        var cost = spell.ManaCostValue.WithX(1);
        if (PaymentContext.For(chooser).Search.CanAfford(chooser, cost, card)) return 3;
        return cost.CheapestTotal <= lands + 1 && Makes(colors, cost) ? 2 : 1;
    }

    private static void AddColors(ManaCost made, HashSet<ManaColor> colors)
    {
        if (made.White > 0) colors.Add(ManaColor.White);
        if (made.Blue > 0) colors.Add(ManaColor.Blue);
        if (made.Black > 0) colors.Add(ManaColor.Black);
        if (made.Red > 0) colors.Add(ManaColor.Red);
        if (made.Green > 0) colors.Add(ManaColor.Green);
    }

    private static bool Makes(HashSet<ManaColor> colors, ManaCost cost) =>
        (cost.White == 0 || colors.Contains(ManaColor.White)) && (cost.Blue == 0 || colors.Contains(ManaColor.Blue))
        && (cost.Black == 0 || colors.Contains(ManaColor.Black)) && (cost.Red == 0 || colors.Contains(ManaColor.Red))
        && (cost.Green == 0 || colors.Contains(ManaColor.Green));
}
