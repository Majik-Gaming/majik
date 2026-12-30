using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The controller puts cards of their own hand on top of their library (CR 401.4), and nobody is shown them.</summary>
internal sealed class PutFromHandOnTopInstructionGame : TriggerInstructionGame
{
    internal override string Id => "put-from-hand-on-top";

    internal override IReadOnlyList<string> Words =>
    [
        "put a card from your hand on top of your library",
        "put two cards from your hand on top of your library in any order",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        for (var i = 0; i < 8; i++) game.Place(you, i % 2 == 0 ? "Memnite" : "Forest", ZoneType.Hand);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var count = words.StartsWith("put two ", StringComparison.Ordinal) ? 2 : 1;
        var library = you.Zones.Library.CardsView.ToArray();
        var hand = you.Zones.Hand.CardsView.ToArray();
        var others = game.Players.Where(seat => seat != you)
            .Select(seat => (seat, seat.Zones.Hand.CardsView.Count, seat.Zones.Library.CardsView.Count)).ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Empty(reveals);
            Assert.Empty(draws);
            var after = you.Zones.Library.CardsView;
            Assert.Equal(library, after.Skip(count * times));
            Assert.Equal(hand.Length - count * times, you.Zones.Hand.CardsView.Count);
            Assert.All(after.Take(count * times), card => Assert.Contains(card, hand));
            foreach (var (seat, held, cards) in others)
            {
                Assert.Equal(held, seat.Zones.Hand.CardsView.Count);
                Assert.Equal(cards, seat.Zones.Library.CardsView.Count);
            }
        };
    }
}
