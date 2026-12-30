using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The controller mills, then takes one eligible card of those milled into their hand (CR 701.17c). The script
/// takes the first it is offered.</summary>
internal sealed class MillThenTakeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "mill-then-take";

    internal override IReadOnlyList<string> Words =>
    [
        "mill three cards. You may put a land card from among them into your hand",
        "mill four cards. You may put an artifact, creature, or land card from among the milled cards into your hand",
        "mill two cards, then you may put a creature or land card from among the cards milled this way into your hand",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        LookAndTakeEffectGame.Stock(game, you, ["Memnite", "Grizzly Bears"]);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var count = words.Split(' ')[1] switch { "two" => 2, "three" => 3, "four" => 4, var other => throw new ArgumentException(other) };
        var library = you.Zones.Library.CardsView.ToArray();
        var hand = you.Zones.Hand.CardsView.ToArray();
        var others = game.Players.Where(seat => seat != you)
            .Select(seat => (seat, seat.Zones.Library.CardsView.Count)).ToArray();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Empty(draws);
            Assert.Equal(library.Skip(count * times), you.Zones.Library.CardsView);
            var milled = library.Take(count * times).ToArray();
            var taken = milled.Where(card => card.Zone == ZoneType.Hand).ToArray();
            Assert.Equal(times, taken.Length);
            Assert.Equal(hand.Length + times, you.Zones.Hand.CardsView.Count);
            Assert.All(milled.Except(taken), card => Assert.Equal(ZoneType.Graveyard, card.Zone));
            foreach (var (seat, cards) in others) Assert.Equal(cards, seat.Zones.Library.CardsView.Count);
        };
    }
}
