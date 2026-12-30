using FluentAssertions;
using Majik.Core.Abilities;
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
    [Fact(Skip = "Blocked by Majik-Gaming/majik#6068")]
    public async Task APaidReturnOnTheStackResolvesInBothForks()
    {
        using var live = new TestGame(carol: new());
        var land = live.Place(live.Alice, "Buried Ruin");
        var target = live.Place(live.Alice, "Mind Stone", ZoneType.Graveyard);
        live.AddMana(live.Alice, "2");
        var ability = land.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);
        (await live.ActivateAsync(live.Alice, ability, target)).Should().BeTrue();
        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            branch.State.StackCopyIssues.Should().BeEmpty();
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            branch.State.CardMap[target.InstanceId].Zone.Should().Be(ZoneType.Hand);
            branch.State.CardMap[land.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
        }
        target.Zone.Should().Be(ZoneType.Graveyard);
        await live.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData("Dutiful Return", "4B", ZoneType.Hand)]
    [InlineData("Reinforcements", "W", ZoneType.Library)]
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

    /// <summary>"Return it" names the card the Aura became, in every branch (CR 400.7e, 603.10a).</summary>
    [Fact]
    public async Task AnAurasReturnOnTheStack_ReturnsTheCard_InEveryBranch()
    {
        using var live = new TestGame(carol: new());
        var host = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        var aura = (Permanent)live.Place(live.Alice, "Rancor");
        using (live.Game.EnterScope())
        {
            aura.AttachTo(host);
            live.Services.Zones.MoveCard(aura, ZoneType.Battlefield, ZoneType.Graveyard);
            live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        }

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            branch.State.StackCopyIssues.Should().BeEmpty();
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            branch.State.CardMap[aura.InstanceId].Zone.Should().Be(ZoneType.Hand);
        }
        aura.Zone.Should().Be(ZoneType.Graveyard);
        await live.ResolveAsync();
        aura.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>A trigger limited to once each turn is carried while it waits and on the stack, and the use it took is
    /// carried with it (CR 603.2, 603.10a). The source leaves with the permanent it watches.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AReturnBatchTrigger_IsCarriedWithTheUseItTook(bool stacked, bool sourceLeavesToo)
    {
        using var live = new TestGame(alice: new(Deck: Enumerable.Repeat("Wastes", 5).ToArray()), carol: new());
        var watcher = (Permanent)live.Place(live.Alice, "Tameshi, Reality Architect");
        var land = (Permanent)live.Place(live.Bob, "Forest");
        var later = (Permanent)live.Place(live.Alice, "Plains");
        live.SetTurn(live.Alice);
        using (live.Game.EnterScope())
        {
            Majik.Core.Services.ZoneMove[] moves = sourceLeavesToo
                ? [new(watcher, ZoneType.Hand), new(land, ZoneType.Hand)] : [new(land, ZoneType.Hand)];
            await live.Services.Zones.MoveCardsToAsync(moves, ResolutionContext.For(live.Alice, null, null, chosenTargets: null));
            if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        }

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            branch.State.StackCopyIssues.Should().BeEmpty();
            var you = branch.Game.Players.Single(player => player.Name == live.Alice.Name);
            using (branch.Driver.Open())
            {
                await branch.Driver.PriorityRoundAsync();
                you.Zones.Library.Count.Should().Be(4);
                branch.Game.Services.Zones.MoveCard(branch.State.CardMap[later.InstanceId], ZoneType.Battlefield, ZoneType.Hand);
                await branch.Driver.PriorityRoundAsync();
            }
            you.Zones.Library.Count.Should().Be(4, "it has triggered this turn");
        }
        live.Alice.Zones.Library.Count.Should().Be(5, "a branch changes only itself");
        await live.ResolveAsync();
        live.Alice.Zones.Library.Count.Should().Be(4);
    }
}
