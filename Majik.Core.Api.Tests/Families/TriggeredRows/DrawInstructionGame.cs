using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DrawInstructionGame : TriggerInstructionGame
{
    internal override string Id => "draw";

    internal override IReadOnlyList<string> Words => ["draw a card", "draw two cards", "you may draw a card"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = game.Players.Select(seat => (seat, seat.Zones.Hand.GetCards().Count())).ToArray();
        var each = Number(words);
        return times =>
        {
            // The actor of an entry keeps no card in hand: what entered left it.
            foreach (var (seat, hand) in before) Assert.Equal(hand + (seat == you ? times * each : 0), seat.Zones.Hand.GetCards().Count());
        };
    }
}
