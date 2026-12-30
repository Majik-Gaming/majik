using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The resolving card is exiled, not put into the graveyard (CR 608.2n).</summary>
internal sealed class ExileThisSpellGame : BoardSpellGame
{
    internal override string Row => "exile-this-spell";
    internal override string Words => "exile Instruction Fixture";
    internal override IEnumerable<string> OtherWords => ["exile a card", "exile Another Fixture"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var name = words["exile ".Length..];
        return new(
            () => string.Join(",", game.Players.SelectMany(seat => new[] { ZoneType.Exile, ZoneType.Graveyard }
                .Where(zone => seat.Zones.GetZone(zone).GetCards().Any(card => card.Name == name)))),
            ZoneType.Exile.ToString());
    }
}
