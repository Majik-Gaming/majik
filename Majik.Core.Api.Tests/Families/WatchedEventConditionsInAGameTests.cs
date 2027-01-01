using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEventConditionsInAGameTests
{
    private const string SnakeLine = "At the beginning of each upkeep, if you control no Snakes, create a 1/1 black Snake creature token with deathtouch.";
    private const string PowerLine = "Whenever you attack while creatures you control have total power 8 or greater, put a +1/+1 counter on target creature.";

    // Modern Horizons 3 release notes: if its controller gets a Snake in response, Ophiomancer creates no token (CR 603.4).
    [Theory]
    [InlineData(2, true, false, false)]
    [InlineData(2, false, true, false)]
    [InlineData(2, false, false, true)]
    [InlineData(4, true, false, false)]
    [InlineData(4, false, true, false)]
    [InlineData(4, false, false, true)]
    public async Task TheSnakeConditionIsAskedTwice(int seats, bool startsWithSnake, bool addInResponse, bool makesToken)
    {
        using var game = Seats(seats);
        var source = Place(game, SnakeLine);
        var snake = startsWithSnake ? Snake(game) : null;
        var active = game.Players[^1];
        game.SetTurn(active);
        game.Script(active).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.Equal(!startsWithSnake, game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Any(ability => ability.Source == source));
            if (snake is not null) game.Leave(snake, ZoneType.Exile);
            if (addInResponse) Snake(game);
            return Core.Players.Agents.PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);
        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        if (!makesToken) Assert.Empty(tokens);
        else
        {
            var token = Assert.Single(tokens);
            Assert.True(token.HasSubtype(CardSubtype.Snake));
            Assert.True(token.HasEffectiveKeyword("Deathtouch"));
        }
    }

    // Star Trek ruling for Worf: the completed declaration fixes whether the total-power condition was met.
    [Theory]
    [InlineData(2, 6, true)]
    [InlineData(2, 5, false)]
    [InlineData(4, 6, true)]
    [InlineData(4, 5, false)]
    public async Task WhileReadsTheTotalOnceIncludingCreaturesThatStayedBack(int seats, int power, bool triggers)
    {
        using var game = Seats(seats);
        var source = Place(game, PowerLine);
        var reserve = new WatchedCreatureFixtures.Creature(Power: power).Place(game, game.Alice);
        game.Script(game.Alice).QueueTargets([source]);

        await Declare(game, game.Alice, (source, game.Players[^1]));
        Assert.Equal(triggers, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Any(ability => ability.Source == source));
        game.Leave(reserve, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(triggers ? 1 : 0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static Permanent Snake(TestGame game) =>
        new WatchedCreatureFixtures.Creature(Type: CardSubtype.Snake).Place(game, game.Alice);

    [Theory]
    [InlineData("Midnight Clock", false, "Hour")]
    [InlineData("Paladin of Atonement", true, "+1/+1")]
    public async Task TheUpkeepLineWorksInIsolation(string card, bool needsLifeLoss, string counter)
    {
        using var game = Seats(4);
        var row = EmbeddedCardRepository.Shared.GetByName(card)!;
        var upkeep = Assert.Single(PrintedLines.Of(row), line =>
            line.Text.StartsWith("At the beginning of each upkeep", StringComparison.Ordinal));
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(upkeep.Text, row, out _);
        Assert.NotNull(frame);
        var owner = game.Alice;
        var opponent = game.Players[^1];
        var fixture = needsLifeLoss ? CardDefinition.Creature(card, "", 2, 2) : CardDefinition.Artifact(card, "");
        var source = (Permanent)game.Place(owner, DefinitionBuild.Build(fixture.WithAbility(frame).Build(), owner));
        game.Script(opponent).QueuePriorityAt(StepStateType.End, _ =>
        {
            if (needsLifeLoss) owner.LoseLife(1);
            return Core.Players.Agents.PriorityAction.Pass;
        });
        await game.RunTurnAsync(opponent, 2);
        var placement = Assert.IsType<EffectDef.PutCounters>(frame.Effect);
        Assert.Equal(counter, placement.Counter.Name);
        Assert.Equal(needsLifeLoss ? 0 : 1, source.Counters.Count(placement.Counter));
        await game.RunTurnAsync(opponent, 3);
        Assert.Equal(needsLifeLoss ? 1 : 2, source.Counters.Count(placement.Counter));
    }

    private static Permanent Place(TestGame game, string text)
    {
        var host = new CardEntity { Name = "Fixture Watcher", TypeLine = "Creature", OracleText = text };
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(text, host, out _);
        Assert.NotNull(frame);
        var fixture = CardDefinition.Creature(host.Name, "{1}", 2, 2).WithAbility(frame).Build();
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(fixture, game.Alice));
    }
}
