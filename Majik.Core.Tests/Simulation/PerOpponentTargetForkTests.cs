using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Tests.Simulation;

public sealed class PerOpponentTargetForkTests
{
    [Fact]
    public async Task PaidSpellKeepsItsSeatBindingsInTwoIndependentForks()
    {
        var target = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), 0, 1, TargetRules.None)
            { Description = "up to one target artifact" }.ForEachOpponent();
        var definition = CardDefinition.Sorcery("Seat Removal Fixture", "{B}{R}")
            .Spell(targets => targets.Target(target), new EffectDef.Destroy(new Affected.Target(0, Distributive: true)))
            .Build();
        using var live = new TestGame(carol: new(), dave: new());
        var card = live.Place(live.Alice, DefinitionBuild.Build(definition, live.Alice), ZoneType.Hand);
        var stone = live.Place(live.Bob, "Mind Stone");
        var thopter = live.Place(live.Carol, "Ornithopter");
        live.AddMana(live.Alice, "BR");
        (await live.CastAsync(live.Alice, card, stone, thopter)).Should().BeTrue();

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState);
        var child = SandboxGame.From(fork.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.State.Stack, fork.Game.Services.TurnState);
        foreach (var (source, copy) in new[] { (live.Game, fork), (fork.Game, child) })
        {
            copy.State.StackCopyIssues.Should().BeEmpty();
            var sourceSpell = Assert.IsType<Spell>(source.Services.Stack.Top);
            var copied = Assert.IsType<Spell>(copy.Game.Services.Stack.Top);
            Assert.NotNull(sourceSpell.Program);
            Assert.Same(sourceSpell.Program, copied.Program);
            Assert.Equal(copy.Game.Players[1].Id, copied.RequestForTarget(0)!.OpponentSeat);
            Assert.Equal(copy.Game.Players[2].Id, copied.RequestForTarget(1)!.OpponentSeat);
            copied.HeldTargetsForChange().Slots.Select(slot => slot.Count).Should().Equal(1, 1, 0);
            copied.ChosenTargets.Should().Equal(copy.State.CardMap[stone.InstanceId], copy.State.CardMap[thopter.InstanceId]);
            GameGraph.Of(copy.Game).SharedWith(GameGraph.Of(source)).Should().BeEmpty();
        }

        var childStone = Assert.IsAssignableFrom<Card>(child.State.CardMap[stone.InstanceId]);
        using (child.Driver.Open())
        {
            childStone.ChangeController(child.Game.Players[2]);
            Assert.False(Assert.IsType<Spell>(child.Game.Services.Stack.Top).IsTargetLegal(0));
            await child.Driver.PriorityRoundAsync();
        }

        Assert.Equal(ZoneType.Battlefield, childStone.Zone);
        Assert.Equal(ZoneType.Graveyard, child.State.CardMap[thopter.InstanceId].Zone);
        Assert.Equal(ZoneType.Battlefield, stone.Zone);
        Assert.Equal(ZoneType.Battlefield, thopter.Zone);
        Assert.Equal(ZoneType.Battlefield, fork.State.CardMap[stone.InstanceId].Zone);
        Assert.Equal(ZoneType.Battlefield, fork.State.CardMap[thopter.InstanceId].Zone);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[stone.InstanceId].Zone);
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[thopter.InstanceId].Zone);
        Assert.Equal(1, live.Services.Stack.Count);
    }
}
