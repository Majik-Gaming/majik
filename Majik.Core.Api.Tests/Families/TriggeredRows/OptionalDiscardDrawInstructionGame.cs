using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may discard a card. If you do, draw ..." (CR 118.12, 608.2c): each resolution discards one card of yours
/// and draws as many as it says. Declined, neither happens.</summary>
internal sealed class OptionalDiscardDrawInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Cards = 20;

    internal override string Id => "may-discard-to-draw";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfEntryEventGame or SelfDeathEventGame or SelfAttackEventGame and not FirstAttackEventGame or SelfEntryOrAttackEventGame
            or SelfCombatDamageEventGame or BecomesTappedEventGame or SelfBecomesTargetEventGame
            ? at.Excludes(this, head, words)
            : "CR 118.12: no other event has a game of this offer yet.";

    internal override IReadOnlyList<string> Words =>
    [
        "you may discard a card. If you do, draw a card",
        "you may discard a card. If you do, draw two cards",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        for (var i = 0; i < Cards; i++)
        {
            game.Place(you, "Forest", ZoneType.Library);
            game.Place(you, "Island", ZoneType.Hand);
        }
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var drawn = words.EndsWith("two cards", StringComparison.Ordinal) ? 2 : 1;
        var seats = game.Players.Select(seat => (Seat: seat, Hand: seat.Zones.Hand.CardsView.Count,
            Library: seat.Zones.Library.CardsView.Count, Islands: Discarded(seat))).ToArray();
        return times =>
        {
            foreach (var (seat, hand, library, islands) in seats)
            {
                var mine = seat == you ? times : 0;
                Assert.Equal(hand + mine * (drawn - 1), seat.Zones.Hand.CardsView.Count);
                Assert.Equal(library - mine * drawn, seat.Zones.Library.CardsView.Count);
                Assert.Equal(islands + mine, Discarded(seat));
            }
        };
    }

    private static int Discarded(Player seat) => seat.Zones.Graveyard.CardsView.Count(card => card.Name == "Island");
}
