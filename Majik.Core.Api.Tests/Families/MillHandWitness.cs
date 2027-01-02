using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class MillHandWitness
{
    internal static int Count(string words)
    {
        var name = words.Split(' ')[words.StartsWith("each player ", StringComparison.Ordinal) ? 3 : 1];
        return name switch { "two" => 2, "three" => 3, "four" => 4, "five" => 5, _ => throw new ArgumentException(words) };
    }

    internal static void Stock(TestGame game, Player you, string words, bool forceTreasure = false)
    {
        var witness = words.Contains("Plains", StringComparison.Ordinal) ? "Plains"
            : words.Contains("noncreature, nonland", StringComparison.Ordinal) ? "Opt"
            : words.Contains("Hero or enchantment", StringComparison.Ordinal) ? "Rancor"
            : words.Contains("Aura or Equipment", StringComparison.Ordinal) ? "Bonesplitter"
            : words.Contains("artifact", StringComparison.Ordinal) ? "Memnite"
            : words.Contains("land card", StringComparison.Ordinal) ? "Forest"
            : "Grizzly Bears";
        var nonmatch = witness == "Opt" ? "Grizzly Bears" : "Lightning Bolt";
        for (var i = 0; i < 24; i++)
        {
            var card = game.Place(you, forceTreasure || i % 2 == 0 ? nonmatch : witness, ZoneType.Library);
            you.Zones.Library.RemoveCard(card);
            you.Zones.Library.InsertCardAt(0, card);
        }
    }

    internal static Action<int> Watch(TestGame game, Player you, string words, bool expectTreasure = false)
    {
        var count = Count(words);
        var library = you.Zones.Library.CardsView.ToArray();
        var hand = you.Zones.Hand.CardsView.ToArray();
        var fromGraveyard = words.Contains(" from your graveyard ", StringComparison.Ordinal);
        var moves = fromGraveyard ? game.Record<CardMovedEvent>() : null;
        var others = game.Players.Where(seat => seat != you)
            .Select(seat => (seat, seat.Zones.Library.CardsView.Count)).ToArray();
        var draws = game.Record<CardDrawnEvent>();
        var treasures = expectTreasure ? TreasureCount() : 0;
        return times =>
        {
            Assert.Empty(draws);
            Assert.Equal(library.Skip(count * times), you.Zones.Library.CardsView);
            var milled = library.Take(count * times).ToArray();
            var taken = you.Zones.Hand.CardsView.Except(hand).ToArray();
            Assert.Equal(expectTreasure ? 0 : times, taken.Length);
            if (expectTreasure) Assert.Equal(treasures + times * Doubled(), TreasureCount());
            if (moves is not null)
            {
                // An event can put a creature into the graveyard after this watch starts (CR 603.6c).
                Assert.All(taken, card => Assert.Contains(moves, move => ReferenceEquals(move.ArrivedCard, card)
                    && move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Hand));
            }
            else
                Assert.All(taken, card => Assert.Contains(card, milled));
            Assert.All(milled.Except(taken), card => Assert.True(card.Zone is ZoneType.Graveyard or ZoneType.Exile));
            foreach (var (seat, cards) in others) Assert.Equal(cards, seat.Zones.Library.CardsView.Count);
        };

        int TreasureCount() => you.Zones.Battlefield.CardsView.Count(card => card.Name == "Treasure Token");
        // CR 614.1a: each Doubling Season makes twice as many.
        int Doubled() => 1 << you.Zones.Battlefield.CardsView.Count(card => card.Name == "Doubling Season");
    }
}
