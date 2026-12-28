using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedDepartureEventGame : TriggerEventGame
{
    internal override string Id => "departure";

    internal override IReadOnlyList<string> Heads => [
        "Whenever another creature you control dies", "Whenever another creature you control leaves the battlefield",
        "Whenever a creature an opponent controls dies",
    ];

    // Two die, one is exiled, and a creature of the other side dies: "dies" counts two, "leaves the battlefield" three
    // of the two it is shown here (CR 700.4, 603.6c).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var happened = watch();
        var actor = Actor(game, you, head);
        var other = actor == you ? game.Players.First(seat => seat != you) : you;
        for (var death = 0; death < 2; death++)
        {
            DiesDrawProof.Kill(game, Creature(game, actor));
            await game.ResolveAsync();
        }

        game.Leave(Creature(game, actor), ZoneType.Exile);
        await game.ResolveAsync();
        DiesDrawProof.Kill(game, Creature(game, other));
        await game.ResolveAsync();
        happened(head.EndsWith("dies", StringComparison.Ordinal) ? 2 : 3);
    }
}
