using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class EntryHistoryAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(100, 10)]
    public async Task FilteringForRecentEntrantsAddsNoAllocationToABattlefieldCount(int size, int recent)
    {
        using var game = new TestGame(seed: 3991);
        for (var i = 0; i < recent; i++) await game.EnterAsync(game.Alice, "Grizzly Bears");
        for (var i = recent; i < size; i++) game.Place(game.Alice, "Grizzly Bears");
        var creature = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl;
        var all = Quantity.Count(Selector.Permanents(creature));
        var entrants = Quantity.Count(Selector.Permanents(creature & new ObjectFilter.EnteredThisTurn()));
        var scope = new LiveScope(null, game.Alice, game.Services.Effects);
        var initial = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var count = 0;

        var baseline = AllocationMeasurement.MeasureBytes(CountAll).RequireClean();
        Assert.Equal(size, count);
        var measured = AllocationMeasurement.MeasureBytes(CountEntrants).AtMost(baseline);
        Assert.Equal(recent, count);
        Assert.Equal(initial, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        output.WriteLine($"{size} candidates, {recent} matching. 128 counts: {baseline} bytes without the clause, {measured} bytes with it.");

        void CountAll()
        {
            for (var i = 0; i < 128; i++) count = LiveDefinition.Evaluate(all, scope);
        }

        void CountEntrants()
        {
            for (var i = 0; i < 128; i++) count = LiveDefinition.Evaluate(entrants, scope);
        }
    }
}
