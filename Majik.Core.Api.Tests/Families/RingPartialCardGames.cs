using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RingPartialCardGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Boromir, Warden of the Tower", 3)]
    public async Task BoromirIsSacrificedBeforeTheOtherCreaturesGainIndestructibleAndChoose(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var boromir = game.Place(you, "Boromir, Warden of the Tower");
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var chosen = (Permanent)game.Place(you, "Runeclaw Bear");
        var opponent = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(you).QueueFromBattlefield(options =>
        {
            Assert.Equal(2, options.Count);
            Assert.Contains(first, options);
            Assert.Contains(chosen, options);
            Assert.True(CombatAbilities.HasIndestructible(first));
            Assert.True(CombatAbilities.HasIndestructible(chosen));
            Assert.False(CombatAbilities.HasIndestructible(opponent));
            return chosen;
        });

        Assert.True(await game.ActivateAsync(you, Assert.Single(boromir.Abilities.OfType<IActivatedAbility>())));
        Assert.Equal(ZoneType.Graveyard, boromir.Zone);
        await game.ResolveAsync();
        Assert.Same(chosen, you.Ring?.RingBearer);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Shortcut to Mushrooms", 1)]
    public async Task ShortcutTemptsFromItsOwnEntry(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var bear = game.Place(you, "Grizzly Bears");
        game.Enter(game.Bob, "Forest");
        game.Enter(you, Fixture(you, "Shortcut to Mushrooms", 1));
        await game.ResolveAsync();
        Assert.Same(bear, you.Ring?.RingBearer);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Sméagol, Helpful Guide", 1)]
    public async Task SmeagolChecksTheDeadCreaturesLastController(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var watcher = game.Place(you, Fixture(you, "Sméagol, Helpful Guide", 1));
        var bears = game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(you);
        game.Leave(game.Place(game.Bob, "Runeclaw Bear"), ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Null(you.Ring);

        game.SetTurn(you, turn: 3);
        bears.ChangeController(you);
        game.Leave(bears, ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(watcher, you.Ring?.RingBearer);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Frodo Baggins", 1)]
    public async Task FrodoTemptsForItselfAndOtherLegendaryCreaturesOnItsSide(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var completed = game.Record<RingTemptedEvent>();
        var frodo = Fixture(you, "Frodo Baggins", 1);
        game.Enter(you, frodo);
        await game.ResolveAsync();
        Assert.Same(frodo, Assert.Single(completed).Chosen);

        game.Enter(you, "Grizzly Bears");
        game.Enter(game.Bob, "Gandalf, Friend of the Shire");
        await game.ResolveAsync();
        Assert.Single(completed);

        var gondor = (Permanent)game.Game.CreateCard(you, "Boromir, Warden of the Tower");
        game.Script(you).QueueFromBattlefield(gondor);
        game.Enter(you, gondor);
        await game.ResolveAsync();
        Assert.Equal(2, completed.Count);
        Assert.Same(gondor, completed[1].Chosen);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Faramir, Field Commander", 1)]
    public async Task FaramirDrawsAfterYourCreatureDies(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, "Faramir, Field Commander");
        var draw = game.Place(you, "Plains", ZoneType.Library);
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(you);
        game.Leave(game.Place(game.Bob, "Runeclaw Bear"), ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Library, draw.Zone);

        game.SetTurn(you, turn: 3);
        other.ChangeController(you);
        game.Leave(other, ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Hand, draw.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Faramir, Field Commander", 2)]
    public Task FaramirCreatesASoldierForAnotherBearer(int seats) =>
        WatcherUsesThisChoice("Faramir, Field Commander", seats);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Galadriel of Lothlórien", 1)]
    public Task GaladrielScriesForAnotherBearer(int seats) =>
        WatcherUsesThisChoice("Galadriel of Lothlórien", seats);

    private static async Task WatcherUsesThisChoice(string name, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var faramir = name.StartsWith("Faramir", StringComparison.Ordinal);
        var source = faramir ? game.Place(you, name) : game.Place(you, Fixture(you, name, 1));
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        var lookout = game.Place(you, "Plains", ZoneType.Library);
        var next = game.Place(you, "Island", ZoneType.Library);
        game.Script(you).QueueFromBattlefield(source);
        await RingTemptationGames.Tempt(game, you);
        await game.ResolveAsync();
        Assert.Equal(2, you.Zones.Battlefield.Count);
        Assert.Same(lookout, you.Zones.Library.GetCards().First());

        game.Script(you).QueueFromBattlefield(bear);
        if (!faramir) game.Script(you).QueueScryDecision(new([lookout], [next]));
        await RingTemptationGames.Tempt(game, you);
        await game.ResolveAsync();
        if (faramir)
        {
            var token = Assert.Single(you.Zones.Battlefield.GetCards().OfType<Permanent>(), permanent => permanent.IsToken);
            Assert.Equal("Human Soldier", token.Name.Replace(" Token", "", StringComparison.Ordinal));
        }
        else Assert.Same(next, you.Zones.Library.GetCards().First());
    }

    private static Permanent Fixture(Player you, string name, int line)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = PrintedLines.Of(row).Single(candidate => candidate.Number == line);
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(printed.Text, row, out _);
        var builder = name == "Shortcut to Mushrooms"
            ? CardDefinition.Enchantment(name, "") : CardDefinition.Creature(name, "", 2, 3);
        return (Permanent)DefinitionBuild.Build(builder.WithAbility(Assert.IsType<TriggeredAbilityDef>(frame)).Build(), you);
    }
}
