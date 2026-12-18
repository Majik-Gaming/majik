using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6518 — a group-damage spell and a copy of it, forked and forked again: each resolution counts its X once as it
/// resolves (CR 608.2h), and each branch deals what the live game deals.
/// </summary>
public sealed class GroupDamageForkTests
{
    [Fact]
    public async Task ACopiedChainReaction_CountsAtEachResolution_InEveryBranch()
    {
        using var live = new TestGame(carol: new());
        var reaction = live.Place(live.Alice, "Chain Reaction", ZoneType.Hand);
        var twincast = live.Place(live.Bob, "Twincast", ZoneType.Hand);
        ICard[] walls =
        [
            live.Place(live.Alice, "Wall of Stone"), live.Place(live.Bob, "Wall of Stone"), live.Place(live.Carol, "Wall of Stone"),
        ];
        ICard[] bears = [live.Place(live.Bob, "Grizzly Bears"), live.Place(live.Carol, "Grizzly Bears")];

        live.AddMana(live.Alice, "2RR");
        (await live.CastAsync(live.Alice, reaction)).Should().BeTrue();
        var stack = live.Services.Stack;
        live.AddMana(live.Bob, "UU");
        (await live.CastAsync(live.Bob, twincast, stack.Top!)).Should().BeTrue();
        await live.Services.Resolver.ResolveTopAsync(stack, live.Script, live.Context());

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            branch.State.StackCopyIssues.Should().BeEmpty();
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            // The copy resolves first: X is 5, so the Bears die and each Wall has 5 damage.
            foreach (var card in bears) branch.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            foreach (var card in walls)
            {
                var wall = (Permanent)branch.State.CardMap[card.InstanceId];
                if (branch.Game.Services.Stack.IsEmpty) wall.Zone.Should().Be(ZoneType.Graveyard);
                else wall.MarkedDamage.Should().Be(5);
            }
        }

        foreach (var card in walls.Concat(bears)) card.Zone.Should().Be(ZoneType.Battlefield, "a branch changes only itself");
        await live.ResolveAsync();
        // The original counts the three Walls left, and 5 + 3 is their toughness.
        foreach (var card in walls.Concat(bears)) card.Zone.Should().Be(ZoneType.Graveyard, card.Name);
    }
}
