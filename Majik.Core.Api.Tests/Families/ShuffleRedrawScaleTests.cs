using System.Diagnostics;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class ShuffleRedrawScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task FourGraveyardsMoveInOneBatch(int graveyardSize)
    {
        using var game = new TestGame(carol: new(), dave: new());
        foreach (var player in game.Players)
        {
            for (var i = 0; i < 8; i++) game.Place(player, "Island", ZoneType.Library);
            for (var i = 0; i < graveyardSize; i++) game.Place(player, "Mountain", ZoneType.Graveyard);
        }

        await ScenarioKit.Cast(game, game.Alice, "Echo of Eons", "4UU");
        var draws = game.Record<CardDrawnEvent>();
        var groups = game.Record<CardsMovedTogetherEvent>();

        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        await game.ResolveAsync();
        output.WriteLine($"{graveyardSize} cards per graveyard: {(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms CPU, "
            + $"{GC.GetTotalAllocatedBytes(precise: true) - bytes:N0} bytes");

        var moved = groups.Where(e => e.Moves.Moves.Any(m => m.ToZone == ZoneType.Library)).ToArray();
        if (graveyardSize == 0) Assert.Empty(moved);
        else Assert.Equal(4 * graveyardSize, Assert.Single(moved).Moves.Moves.Count);
        Assert.Equal(28, draws.Count);
    }
}
