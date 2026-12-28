using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntrantComparisonInAGameTests
{
    [Fact]
    public async Task ASourceThatBlinkReturnsGetsNoCounterButTheClueStillAppears()
    {
        using var game = new TestGame();
        var frame = TriggerProductGame.Frame("Whenever a creature you control enters",
            "if its power is greater than this creature's power or its toughness is greater than this creature's toughness, "
            + "put a +1/+1 counter on this creature and investigate");
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        var original = source.Ref;
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.NotEqual(original, source.Ref);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 3, 3));
        await game.ResolveAsync();

        Assert.Equal(0, Counters(source));
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => CurrentCharacteristics.HasSubtype(card, CardSubtype.Clue));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PhasingKeepsOldStatisticsButDoesNotAllowCountersOnAnAbsentSource(bool phaseEntrant)
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        var entrant = (Permanent)game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        using (game.Game.EnterScope()) PhaseGroups.Apply([phaseEntrant ? entrant : source], []);
        await game.ResolveAsync();
        Assert.Equal(phaseEntrant ? 1 : 0, Counters(source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASourceWithoutCreatureCharacteristicsCannotEvolve(bool beforeEntry)
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        if (beforeEntry)
        {
            game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
            game.Services.Effects.Register(TypeEffects.NotACreature(source));
        }
        game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(beforeEntry ? 0 : 1, game.Services.Stack.GetAll().Count());
        if (!beforeEntry)
        {
            game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
            game.Services.Effects.Register(TypeEffects.NotACreature(source));
        }
        await game.ResolveAsync();
        Assert.Equal(0, Counters(source));
    }

    [Fact]
    public async Task SeparateEvolveInstancesKeepTheirOwnStackEntries()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2).WithKeyword("Evolve").WithKeyword("Evolve").Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        game.Enter(game.Alice, "Colossal Dreadmaw");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(2, game.Services.Stack.GetAll().Count());
        await game.ResolveAsync();
        Assert.Equal(2, Counters(source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LosingEvolveStopsFutureTriggersButKeepsAFiringThatAlreadyHappened(bool beforeEntry)
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        if (beforeEntry) game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(beforeEntry ? 0 : 1, game.Services.Stack.GetAll().Count());
        if (!beforeEntry) game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        await game.ResolveAsync();
        Assert.Equal(beforeEntry ? 0 : 1, Counters(source));
    }

    [Fact]
    public async Task AnAnthemIsSeenWhenTheSourceAndAnotherCreatureEnterTogether()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Honor of the Pure");
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 2).WithKeyword("Evolve").Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var entrant = game.Place(game.Alice, "Silvercoat Lion", ZoneType.Hand);
        game.Services.Zones.MoveCardsTo([new ZoneMove(source, ZoneType.Battlefield, game.Alice),
            new ZoneMove(entrant, ZoneType.Battlefield, game.Alice)]);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(source));
    }

    [Fact]
    public async Task AChangeOfControlChangesWhoseEntryIsWatched()
    {
        using var game = new TestGame();
        var source = PutEvolveCreature(game);
        using (game.Game.EnterScope()) source.ChangeController(game.Bob);
        game.Enter(game.Alice, "Hill Giant");
        game.Enter(game.Bob, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
        Assert.Same(game.Bob, firing.Controller);
        using (game.Game.EnterScope()) source.ChangeController(game.Alice);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(source));
    }

    [Theory]
    [InlineData(-1, 3, "Wall of Wood")]
    [InlineData(0, 1, "Arcbound Worker")]
    public async Task TheComparisonSeesNegativePowerAndCountersAsTheCreatureEnters(int power, int toughness, string name)
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Fixture Source", "", power, toughness).WithKeyword("Evolve").Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        game.Enter(game.Alice, name);
        await game.ResolveAsync();
        Assert.Equal(1, Counters(source));
    }

    [Fact]
    public async Task ABranchCanLoseTheComparisonWithoutChangingTheOriginalGame()
    {
        using var game = new TestGame(carol: new());
        var source = PutEvolveCreature(game);
        game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
        var fork = SandboxGame.From(game.Players, new GameRandom(2604), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var objects = fork.State.PlayerFor(game.Alice).Zones.Battlefield.CardsView;
        var forkedSource = (Permanent)objects.Single(card => card.Name == source.Name);
        var forkedEntrant = (Permanent)objects.Single(card => card.Name == "Hill Giant");
        using (fork.Driver.Open())
        {
            fork.Game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(forkedEntrant, -1, -1));
            await fork.Driver.PriorityRoundAsync();
        }
        await game.ResolveAsync();
        Assert.Equal(0, Counters(forkedSource));
        Assert.Equal(1, Counters(source));
    }
}
