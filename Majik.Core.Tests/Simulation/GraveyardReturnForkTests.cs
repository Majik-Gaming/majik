using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>A graveyard return spell on the stack, forked and forked again: each branch returns what the live game returns
/// (CR 608.2b).</summary>
public sealed class GraveyardReturnForkTests
{
    [Theory]
    [InlineData("Dutiful Return", "4B", ZoneType.Hand)]
    [InlineData("Zombify", "3B", ZoneType.Battlefield)]
    public async Task ASpellOnTheStack_ReturnsItsTargets_InEveryBranch(string name, string mana, ZoneType to)
    {
        using var live = new TestGame(carol: new());
        var spell = live.Place(live.Alice, name, ZoneType.Hand);
        var target = live.Place(live.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var other = live.Place(live.Alice, "Hill Giant", ZoneType.Graveyard);
        live.AddMana(live.Alice, mana);
        live.Script(live.Alice).QueueTargets([target]);
        (await live.CastAsync(live.Alice, spell)).Should().BeTrue();

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            branch.State.StackCopyIssues.Should().BeEmpty();
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            branch.State.CardMap[target.InstanceId].Zone.Should().Be(to);
            branch.State.CardMap[other.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        }

        target.Zone.Should().Be(ZoneType.Graveyard, "a branch changes only itself");
        await live.ResolveAsync();
        target.Zone.Should().Be(to);
        StateFingerprint.Of(fork.Game.Players, fork.Game.Services.Stack, fork.Game.Services.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(child.Game.Players, child.Game.Services.Stack, child.Game.Services.Triggers.PendingCount));
    }
}
