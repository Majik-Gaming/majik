using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6518 — a group spell on the stack and a copy of it, forked and forked again: each branch removes what the live game
/// removes, with the X announced for the original (CR 707.10).
/// </summary>
public sealed class GroupRemovalForkTests
{
    [Fact]
    public async Task ACopiedGroupSpell_RemovesTheSameGroup_InEveryBranch()
    {
        using var live = new TestGame(carol: new());
        var gaze = live.Place(live.Alice, "Gaze of Granite", ZoneType.Hand);
        var twincast = live.Place(live.Bob, "Twincast", ZoneType.Hand);
        var petal = live.Place(live.Alice, "Lotus Petal");
        var ring = live.Place(live.Bob, "Sol Ring");
        var bears = live.Place(live.Carol, "Grizzly Bears");
        var courser = live.Place(live.Carol, "Nyxborn Courser");
        var angel = live.Place(live.Carol, "Serra Angel");
        var myr = live.Place(live.Carol, "Darksteel Myr");
        var forest = live.Place(live.Carol, "Forest");
        ICard[] leave = [petal, ring, bears, courser];
        ICard[] stay = [angel, myr, forest];

        live.AddMana(live.Alice, "3BBG");
        live.Script(live.Alice).QueueX(3);
        (await live.CastAsync(live.Alice, gaze)).Should().BeTrue();
        var stack = live.Services.Stack;
        live.AddMana(live.Bob, "UU");
        (await live.CastAsync(live.Bob, twincast, stack.Top!)).Should().BeTrue();
        await live.Services.Resolver.ResolveTopAsync(stack, live.Script, live.Context());
        stack.Top.Should().BeOfType<Spell>().Which.IsCopy.Should().BeTrue();

        var fork = StackForkKnownGapsTests.Fork(live.Game);
        var child = StackForkKnownGapsTests.Fork(fork.Game);
        foreach (var branch in new[] { child, fork })
        {
            branch.State.StackCopyIssues.Should().BeEmpty();
            using (branch.Driver.Open()) await branch.Driver.PriorityRoundAsync();
            branch.Game.Services.Stack.IsEmpty.Should().BeTrue();
            foreach (var card in leave) branch.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Graveyard, card.Name);
            foreach (var card in stay) branch.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Battlefield, card.Name);
        }

        foreach (var card in leave.Concat(stay)) card.Zone.Should().Be(ZoneType.Battlefield, "a branch changes only itself");
        await live.ResolveAsync();
        foreach (var card in leave) card.Zone.Should().Be(ZoneType.Graveyard, card.Name);
        foreach (var card in stay) card.Zone.Should().Be(ZoneType.Battlefield, card.Name);
        StateFingerprint.Of(fork.Game.Players, fork.Game.Services.Stack, fork.Game.Services.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(child.Game.Players, child.Game.Services.Stack, child.Game.Services.Triggers.PendingCount));
    }
}
