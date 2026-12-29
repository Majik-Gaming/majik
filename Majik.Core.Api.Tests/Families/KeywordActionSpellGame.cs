using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KeywordActionSpellGame : BoardSpellGame
{
    internal override string Row => "keyword-action";
    internal override string Words => "target creature you control explores";
    internal override IEnumerable<string> OtherWords => ["target creature an opponent controls explores", "target creature you control explores twice"];
    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var me = casters[0];
        var target = Put(game, me, "Grizzly Bears");
        foreach (var seat in casters.Distinct())
            game.Place(seat, "Forest", ZoneType.Library);
        var events = game.Record<CreatureExploredEvent>();
        return new(() => string.Join(",", events.Select(e => e.Creature == target ? "explored" : "unexpected")),
            string.Join(",", Enumerable.Repeat("explored", casters.Count(seat => seat == me))))
        {
            Chosen = [target],
        };
    }
}
