using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedEntryEventGame : TriggerEventGame
{
    internal const string SelfOrAnother = "Whenever this creature or another creature you control enters";

    internal override string Id => "entry";

    internal override string? CopyEntersAgain(string head) =>
        head.StartsWith("Whenever this creature or another ", StringComparison.Ordinal)
            ? "CR 603.6a, 707.2: a new copy watches its own entry." : TokenEntersAgain(head);

    internal static string? TokenEntersAgain(string head) =>
        head.Contains("nontoken", StringComparison.Ordinal) ? null
            : "CR 104.4b, 603.6a: a new creature token could be another watched entry.";

    internal override IReadOnlyList<string> Heads => [
        "Whenever another creature you control enters", "When another creature you control enters",
        "Whenever a creature an opponent controls enters", "Whenever another nontoken creature you control enters",
        SelfOrAnother,
    ];

    // Two creatures of the side the words name enter, and one of the other side (CR 603.6a).
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var happened = watch();
        var actor = Actor(game, you, head);
        var other = actor == you ? game.Players.First(seat => seat != you) : you;
        foreach (var player in new[] { actor, actor, other })
        {
            var held = Creature(game, player, ZoneType.Hand);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(held, ZoneType.Hand, ZoneType.Battlefield, player);
            await game.ResolveAsync();
        }

        happened(2);
    }
}
