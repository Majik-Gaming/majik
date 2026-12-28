using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class TapGroupAllocationTests(ITestOutputHelper output)
{
    [Fact]
    public void AQuietCombatWindowWithNoGroupTapAllocatesNothingForTheNewCheck()
    {
        using var game = new TestGame();
        foreach (var name in new[] { "Lightning Bolt", "Counterspell", "Abrade", "Island" })
            game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var name in new[] { "Prodigal Sorcerer", "Grizzly Bears", "Sol Ring" })
            game.Place(game.Alice, name);
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        using var scope = game.Game.EnterScope();
        var context = game.Context();
        _ = GroupTapPolicy.MayActBeforeAttackers(context);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var canTap = false;
        var bytes = AllocationMeasurement.MinimumBytes(() => canTap = GroupTapPolicy.MayActBeforeAttackers(context));

        Assert.False(canTap);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        Assert.Equal(0, bytes);
        output.WriteLine($"cards=7 quiet group tap check bytes={bytes}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void BatchAndSingleTapsEndAtTheSameFingerprint(int candidates)
    {
        _ = Measure(candidates, batch: false);
        _ = Measure(candidates, batch: true);

        var baseline = Measure(candidates, batch: false);
        var batch = Measure(candidates, batch: true);
        Assert.Equal(baseline.Fingerprint, batch.Fingerprint);
        if (candidates == 0)
        {
            using var game = new TestGame();
            var bytes = AllocationMeasurement.MinimumBytes(() => Fx.TapTogether([], game.Alice));
            Assert.Equal(0, bytes);
        }
        output.WriteLine($"candidates={candidates} single-tap bytes={baseline.Bytes} batch bytes={batch.Bytes} fingerprint={batch.Fingerprint}");
    }

    private static (string Fingerprint, long Bytes) Measure(int candidates, bool batch)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(42));
        using var game = new TestGame(seed: 42);
        var group = Enumerable.Range(0, candidates).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        using var scope = game.Game.EnterScope();

        var start = GC.GetAllocatedBytesForCurrentThread();
        if (batch) Fx.TapTogether(group, game.Alice);
        else
        {
            // The former mass tap's per-permanent commit and event path.
            using var change = Affecting.ChangeTogether(group);
            foreach (var permanent in group.OfType<Permanent>()) Fx.Tap(permanent, game.Alice);
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        return (StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount), bytes);
    }
}
