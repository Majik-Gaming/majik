using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntrantComparisonInAGameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneEntryMakesOneFiringForEachEligibleWatcher(int watchers)
    {
        using var game = new TestGame();
        var all = new List<Permanent>(watchers);
        for (var i = 0; i < watchers; i++)
        {
            var definition = CardDefinition.Creature($"Fixture Watcher {i}", "", 2, 2).WithKeyword("Evolve").Build();
            all.Add((Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice)));
        }
        game.Enter(game.Alice, "Hill Giant");
        Assert.Equal(watchers, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.All(all, creature => Assert.Equal(1, Counters(creature)));
    }

    [Fact]
    public void EntryChecksWithNoWatchersDoNotAllocateOrChangeTheGame()
    {
        using var game = new TestGame();
        var entrant = game.Place(game.Alice, "Hill Giant");
        var move = new CardMovedEvent(entrant, ZoneType.Hand, ZoneType.Battlefield);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 10_000; i++) game.Services.Triggers.MatchArrivals(move, null);
        }).RequireClean();

        Assert.Equal(0, bytes);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }
}
