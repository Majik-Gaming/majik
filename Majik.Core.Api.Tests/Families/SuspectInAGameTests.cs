using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SuspectInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BecomingSuspectedGrantsBothAbilitiesAtTheTimeOfTheAction(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var printed = EmbeddedCardRepository.Shared.GetByName("Barbed Servitor")!;
        var line = PrintedLines.Of(printed).Single(line => line.Text.Contains("suspect it", StringComparison.Ordinal));
        var definition = CardDefinition.Creature("Suspect fixture", "{B}", 2, 2);
        if (new TriggeredLineFamily().Read(printed, line) is { } read
            && TriggeredLineFamily.Frame(read) is TriggeredAbilityDef trigger)
            definition.WithAbility(trigger);

        var source = game.Enter(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
        var olderLoss = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(olderLoss);
        await game.ResolveAsync();

        Assert.True(source.HasEffectiveKeyword("Menace"));
        Assert.True(CombatAbilities.HasCantBlock(source));

        var laterLoss = AbilityEffects.LoseAll(source);
        game.Services.Effects.Register(laterLoss);
        Assert.False(source.HasEffectiveKeyword("Menace"));
        Assert.False(CombatAbilities.HasCantBlock(source));
        game.Services.Effects.Unregister(laterLoss);
        Assert.True(source.HasEffectiveKeyword("Menace"));
        Assert.True(CombatAbilities.HasCantBlock(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ADesignationSurvivesControlChangesAndPhasingUntilTheObjectLeaves(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Assert.True(SuspectAction.Apply(creature, creature.Ref));
        Assert.False(SuspectAction.Apply(creature, creature.Ref));

        game.Services.Effects.Register(ControlEffects.Gain(creature, game.Bob));
        Assert.Same(game.Bob, creature.Controller);
        PhaseGroups.Apply([creature], []);
        PhaseGroups.Apply([], [creature]);
        Assert.True(creature.IsSuspected);
        Assert.True(CombatAbilities.HasMenace(creature));
        Assert.True(CombatAbilities.HasCantBlock(creature));

        var copy = Assert.Single(TokenFactory.CreateCopies(creature, game.Alice, zones: game.Services.Zones));
        Assert.False(copy.IsSuspected);
        Assert.False(CombatAbilities.HasMenace(copy));

        var oldObject = creature.Ref;
        game.Leave(creature, ZoneType.Exile);
        game.Services.Zones.MoveCard(creature, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.False(SuspectAction.Apply(creature, oldObject));
        Assert.False(creature.IsSuspected);
        Assert.False(CombatAbilities.HasMenace(creature));
        Assert.False(CombatAbilities.HasCantBlock(creature));
    }

    [Fact]
    public void AForkClearsItsOwnDesignationWithBothAbilities()
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Assert.True(SuspectAction.Apply(creature, creature.Ref));

        var fork = SandboxGame.From(game.Players, new GameRandom(7574), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var copied = (Permanent)fork.State.CardMap[creature.InstanceId];
        using (fork.Driver.Open())
        {
            Assert.True(CombatAbilities.HasMenace(copied));
            SuspectAction.Clear([copied], fork.Game.Services.Effects);
            Assert.False(copied.IsSuspected);
            Assert.False(CombatAbilities.HasMenace(copied));
            Assert.False(CombatAbilities.HasCantBlock(copied));
        }

        Assert.True(creature.IsSuspected);
        Assert.True(CombatAbilities.HasMenace(creature));
    }
}
