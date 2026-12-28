using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PutOwnedCommanderSpellGame : BoardSpellGame
{
    internal override string Row => "put-owned-commander";
    internal override string Words => "put your commander into your hand from the command zone";
    internal override IEnumerable<string> OtherWords =>
        ["put an opponent's commander into your hand from the command zone",
         "put your commander into your hand from the graveyard"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var commanders = game.Players.Select(seat => (Seat: seat, Card: CommanderToHandInAGameTests.Designate(game, seat))).ToArray();
        var destination = words.Contains("onto the battlefield", StringComparison.Ordinal) ? ZoneType.Battlefield : ZoneType.Hand;
        return new(() => string.Join(",", commanders.Select(commander => commander.Card.Zone)),
            string.Join(",", commanders.Select(commander => casters.Contains(commander.Seat) ? destination : ZoneType.Command)));
    }
}
