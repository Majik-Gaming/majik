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
    internal const int ShortOfLands = 3;

    internal static IReadOnlyList<object>? Choose(ChoiceRequest request)
    {
        if (request is not { Kind: ChoiceKind.PickOne, Chooser: { } chooser } || !request.Intent.HasAny(BotIntent.Tutor)
            || request.Candidates is not IReadOnlyList<ICard> { Count: > 1 } candidates
            || !candidates.All(card => card.Zone == Zones.ZoneType.Sideboard))
            return null;

        return [Best(chooser, candidates)];
    }

    internal static ICard Best(Player chooser, IReadOnlyList<ICard> candidates, bool nextTurn = false)
    {
        var (lands, colors) = ManaFor(chooser);

        // A needed land beats every spell. Otherwise the first affordable card wins every tie.
        if (NeedsLand(chooser, lands)
            && candidates.FirstOrDefault(IsLand) is { } land) return land;

        var best = candidates[0];
        var bestRank = -1;
        foreach (var card in candidates)
        {
            var rank = Rank(chooser, card, lands, colors, nextTurn);
            if (rank == 3) return card;
            if (rank > bestRank) (best, bestRank) = (card, rank);
        }

        return best;
    }

    internal static bool NeedsLand(Player chooser, int lands) =>
        lands < ShortOfLands && !chooser.Zones.Hand.CardsView.Any(IsLand);

    internal static (int Lands, HashSet<ManaColor> Colors) ManaFor(Player chooser)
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
        return (lands, colors);
    }

    internal static bool IsLand(ICard card) => CurrentCharacteristics.HasType(card, CardType.Land);

    internal static int Rank(Player chooser, ICard card, int lands, HashSet<ManaColor> colors, bool nextTurn)
    {
        if (IsLand(card)) return 0;
        // CR 202.1b — a card with no mana cost cannot be cast for one.
        if (card is not Card { ManaCost.Length: > 0 } spell) return 1;
        // An X of 0 does nothing for these: it must be able to pay for one.
        var cost = spell.ManaCostValue.WithX(1);
        // Next turn every land is untapped (CR 502.3).
        if (nextTurn ? cost.CheapestTotal <= lands && Makes(colors, cost)
            : PaymentContext.For(chooser).Search.CanAfford(chooser, cost, card)) return 3;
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
