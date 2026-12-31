using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal static class DungeonGameBoard
{
    internal static DungeonDefinition Halls(bool undercity, int rooms = 6) => new(
        undercity ? "Fixture Undercity" : "Fixture Mine", undercity,
        Enumerable.Range(0, rooms).Select(room =>
            new DungeonRoomDefinition($"Room {room + 1}", "", room + 1 == rooms ? [] : [room + 1], [],
                _ => ValueTask.CompletedTask)).ToArray());

    internal static void Arrange(TestGame game)
    {
        foreach (var player in game.Players)
            player.Venture.SetOutsideTheGame([Halls(false), Halls(true)]);
    }

    internal static async Task Finish(TestGame game, Player player)
    {
        player.Venture.SetOutsideTheGame([Halls(false, 1)]);
        await game.Game.VentureAsync(player, VentureQuality.AnyDungeon, default);
        await game.ResolveAsync();
    }
}

internal sealed partial class VentureKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^venture into the dungeon$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
    internal override string Id => "venture";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["venture into the dungeon"];
    internal override void Arrange(TestGame game, Player you, int count) => DungeonGameBoard.Arrange(game);

    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var moved = game.Record<VentureMarkerMovedEvent>();
        var taken = game.Record<InitiativeTakenEvent>();
        return count =>
        {
            Assert.Equal(count, moved.Count);
            Assert.All(moved, move => Assert.Same(you, move.Player));
            Assert.DoesNotContain(taken, acquisition => acquisition.Taker == you);
        };
    }
}

internal sealed partial class InitiativeKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^you take the initiative$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
    internal override string Id => "take-initiative";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["you take the initiative"];
    internal override void Arrange(TestGame game, Player you, int count) => DungeonGameBoard.Arrange(game);

    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var taken = game.Record<InitiativeTakenEvent>();
        return count =>
        {
            Assert.Equal(count, taken.Count(acquisition => acquisition.Taker == you));
            if (count != 0) Assert.Same(you, game.Game.Initiative);
        };
    }
}
