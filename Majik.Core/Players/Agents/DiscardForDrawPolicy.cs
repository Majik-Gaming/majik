using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Which card a bot throws away when each discarded card is replaced by a draw ("discard any number of cards, then draw
/// that many"): one it would rather not hold, or none, which ends the choice. Shared by every bot.
/// </summary>
public static class DiscardForDrawPolicy
{
    // With this many lands between the battlefield and the hand, a further land is surplus.
    private const int LandsWanted = 5;

    // A spell this far above the lands in play will not be cast soon.
    private const int ReachAboveLands = 2;

    /// <summary>Whether the question asks for a card to discard for a draw.</summary>
    public static bool Asks(bool optional, BotIntent intent) =>
        optional && intent.HasFlag(BotIntent.Discard) && intent.HasFlag(BotIntent.Draw);

    /// <summary>The next card to discard, or null to stop. <paramref name="candidates"/> are the cards still held.</summary>
    public static ICard? Pick(Player chooser, IReadOnlyList<ICard> candidates)
    {
        var lands = chooser.Zones.Battlefield.GetCards().Count(IsLand);
        var expensive = candidates.Where(c => !IsLand(c) && ManaValue(c) > lands + ReachAboveLands)
            .OrderByDescending(ManaValue).FirstOrDefault();
        if (expensive is not null) return expensive;
        return candidates.Count(IsLand) > Math.Max(0, LandsWanted - lands) ? candidates.First(IsLand) : null;
    }

    /// <summary>Whether a fixed redraw is worth giving up the hand. Only the bot's own hand, public resources
    /// and the library count are read.</summary>
    public static bool ShouldRedraw(Player player, int count) => ShouldRedraw(player, count, leavingHand: null);

    internal static bool ShouldRedraw(Player player, int count, ICard? leavingHand)
    {
        // CR 704.5b — a card must be left for the next draw step.
        if (count >= player.Zones.Library.Count) return false;

        var landsInPlay = player.Zones.Battlefield.GetCards().Count(IsLand);
        var hand = player.Zones.Hand.CardsView;
        var landsToKeep = Math.Min(hand.Count(card => card != leavingHand && IsLand(card)), Math.Max(0, LandsWanted - landsInPlay));
        var reachable = landsInPlay + Math.Min(landsToKeep, ReachAboveLands);
        var usableSpells = hand.Count(card => card != leavingHand && !IsLand(card) && ManaValue(card) <= reachable);
        // A random hand should supply about half its size in immediately useful cards.
        return landsToKeep + usableSpells < (count + 1L) / 2;
    }

    private static bool IsLand(ICard card) => CurrentCharacteristics.HasType(card, CardType.Land);

    private static int ManaValue(ICard card) => ValueObjects.ManaCost.Parse(card.ManaCost ?? "").CheapestTotal;
}
