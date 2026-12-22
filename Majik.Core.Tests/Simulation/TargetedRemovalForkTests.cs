using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>A destroy or exile spell on the stack, forked and forked again: each branch removes the target the live game
/// removes and nothing else (CR 608.2b).</summary>
public sealed class TargetedRemovalForkTests
{
    [Theory]
    [InlineData("Terminate", "BR", ZoneType.Graveyard)]
    [InlineData("Vanishing Verse", "WB", ZoneType.Exile)]
    public async Task ASpellOnTheStack_RemovesItsTarget_InEveryBranch(string name, string mana, ZoneType to)
    {
        using var live = new TestGame(carol: new());
        var spell = live.Place(live.Alice, name, ZoneType.Hand);
        var target = live.Place(live.Carol, "Grizzly Bears");
        var other = live.Place(live.Bob, "Hill Giant");
        live.AddMana(live.Alice, mana);
        (await live.CastAsync(live.Alice, spell, target)).Should().BeTrue();

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            branch.State.StackCopyIssues.Should().BeEmpty();
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            branch.State.CardMap[target.InstanceId].Zone.Should().Be(to);
            branch.State.CardMap[other.InstanceId].Zone.Should().Be(ZoneType.Battlefield);
        }

        target.Zone.Should().Be(ZoneType.Battlefield, "a branch changes only itself");
        await live.ResolveAsync();
        target.Zone.Should().Be(to);
        StateFingerprint.Of(fork.Game.Players, fork.Game.Services.Stack, fork.Game.Services.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(child.Game.Players, child.Game.Services.Stack, child.Game.Services.Triggers.PendingCount));
    }
}
