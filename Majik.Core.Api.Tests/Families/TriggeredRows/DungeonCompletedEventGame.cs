using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DungeonCompletedEventGame : TriggerEventGame
{
    private const string Head = "Whenever you complete a dungeon";
    internal override string Id => "dungeon-completed";
    internal override IReadOnlyList<string> Heads => [Head];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.First(player => player != you);
        await DungeonGameBoard.Finish(game, opponent);

        you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false, 1)]);
        await game.Game.VentureAsync(you, VentureQuality.AnyDungeon, default);
        you.Venture.SetOutsideTheGame([DungeonGameBoard.Halls(false), DungeonGameBoard.Halls(true)]);
        var assert = watch();
        await game.ResolveAsync();
        Assert.Single(you.Venture.Completed);
        assert(1);
    }
}
