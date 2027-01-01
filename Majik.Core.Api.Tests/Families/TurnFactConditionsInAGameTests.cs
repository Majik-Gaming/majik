using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What each of these conditions counts (CR 603.4), beside the product's games of true and false.</summary>
public sealed class TurnFactConditionsInAGameTests
{
    private const string Departed = "if a permanent left the battlefield under your control this turn, you gain 1 life";
    private const string Lands = "if an opponent controls more lands than you, you gain 1 life";
    private const string Coven = "if you control three or more creatures with different powers, you gain 1 life";
    private const string End = "At the beginning of your end step";
    private static readonly string Token = "Fixture Token";

    // It counts from the start of the turn, also before the source was there; the source's own entry is no departure.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADepartureBeforeTheSourceEnteredCounts(bool left)
    {
        using var game = Four();
        var other = Put(game, game.Alice, CardDefinition.Artifact("Fixture Relic", "").Build());
        if (left) game.Leave(other, ZoneType.Graveyard);
        var life = game.Alice.LifeTotal;

        game.Enter(game.Alice, (Card)DefinitionBuild.Build(Card("When this creature enters", Departed), game.Alice));
        await game.ResolveAsync();

        Assert.Equal(life + (left ? 1 : 0), game.Alice.LifeTotal);
    }

    // A token counts, once is enough and two don't trigger twice.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ATokenThatLeftCountsOnce(int tokens)
    {
        using var game = Four();
        Source(game, Departed);
        var made = Enumerable.Range(0, tokens).Select(_ =>
        {
            var token = Put(game, game.Alice, CardDefinition.Creature(Token, "", 1, 1).Build());
            token.IsToken = true;
            return token;
        }).ToArray();
        var life = game.Alice.LifeTotal;

        await AtEndOfTurn(game, () =>
        {
            foreach (var token in made) game.Leave(token, ZoneType.Graveyard);
        }, atMain: true);

        Assert.Equal(life + 1, game.Alice.LifeTotal);
    }

    // CR 702.26: a permanent that phased out never left.
    [Fact]
    public async Task PhasingOutIsNoDeparture()
    {
        using var game = Four();
        Source(game, Departed);
        var relic = Put(game, game.Alice, CardDefinition.Artifact("Fixture Relic", "").Build());
        var life = game.Alice.LifeTotal;

        await AtEndOfTurn(game, () => relic.SetPhasedStatus(new(game.Alice.Id)), atMain: true);

        Assert.Equal(life, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ADepartureOfTheTurnBeforeDoesNotCount()
    {
        using var game = Four();
        Source(game, Departed);
        var relic = Put(game, game.Alice, CardDefinition.Artifact("Fixture Relic", "").Build());
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(relic, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Bob);
        var life = game.Alice.LifeTotal;

        game.SetTurn(game.Alice);
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(life, game.Alice.LifeTotal);
    }

    // CR 603.4: one opponent is enough, and it may be another one as the ability resolves.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherOpponentMayHoldTheMoreLandsOnResolution(bool another)
    {
        using var game = Four();
        Source(game, Lands);
        var first = Land(game, game.Bob);
        var life = game.Alice.LifeTotal;

        await AtEndOfTurn(game, () =>
        {
            game.Leave(first, ZoneType.Graveyard);
            if (another) Land(game, game.Carol);
        });

        Assert.Equal(life + (another ? 1 : 0), game.Alice.LifeTotal);
    }

    // CR 800.4a: the only opponent with more lands has left the game.
    [Fact]
    public async Task AnOpponentWhoLeftControlsNoLands()
    {
        using var game = Four();
        Source(game, Lands);
        Land(game, game.Bob);
        var life = game.Alice.LifeTotal;

        await AtEndOfTurn(game, () => _ = game.Game.ConcedeWhenNextChecked(game.Bob));

        Assert.Equal(life, game.Alice.LifeTotal);
    }

    // Not the same three both times, and a negative power is a number of its own (CR 107.1b).
    [Fact]
    public async Task OtherCreaturesMayMakeTheDifferentPowersOnResolution()
    {
        using var game = Four();
        Source(game, Coven);
        var small = Put(game, game.Alice, CardDefinition.Creature("Fixture One", "", 1, 4).Build());
        Put(game, game.Alice, CardDefinition.Creature("Fixture Three", "", 3, 4).Build());
        var spare = Put(game, game.Alice, CardDefinition.Creature("Fixture Spare", "", 0, 4).Build());
        var life = game.Alice.LifeTotal;

        await AtEndOfTurn(game, () =>
        {
            game.Leave(small, ZoneType.Graveyard);
            spare.Counters.Add(CounterType.MinusOneMinusOne);
        });

        Assert.Equal(life + 1, game.Alice.LifeTotal);
    }

    // CR 603.5, 701.23b, 701.24: declined, nothing is searched; accepted, the library is shuffled also when no card
    // is taken.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LandTaxShufflesAfterASearchThatTakesNothing(bool searches)
    {
        using var game = Four();
        game.Place(game.Alice, "Land Tax");
        Land(game, game.Players[^1]);
        var plains = game.Place(game.Alice, "Plains", ZoneType.Library);
        game.Script(game.Alice).QueueYesNo(searches);
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        var shuffles = 0;
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => shuffles++);
        game.SetTurn(game.Alice, StepStateType.Untap, 2);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(searches ? 1 : 0, shuffles);
        Assert.Equal(ZoneType.Library, plains.Zone);
    }

    // The words ask for a Plains card, not a basic one (CR 205.3i).
    [Fact]
    public async Task TheKnightFindsANonbasicPlains()
    {
        using var game = Four();
        Land(game, game.Carol);
        var garden = game.Place(game.Alice, "Temple Garden", ZoneType.Library);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueLibraryPick(cards => cards.FirstOrDefault(card => card == garden));
        // CR 614.1c: pay no life, so the land enters tapped.
        game.Script(game.Alice).QueueYesNo(false);

        game.Enter(game.Alice, "Knight of the White Orchid");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, garden.Zone);
    }

    // CR 614.1c, 603.4: the words don't say "another", so a Caravan that enters tapped is the tapped creature itself.
    [Fact]
    public async Task TheCaravanThatEntersTappedCountsItself()
    {
        using var game = Four();
        game.Place(game.Bob, "Authority of the Consuls");

        var caravan = (Permanent)await game.EnterAsync(game.Alice, "Supply Caravan");
        Assert.True(caravan.IsTapped);
        await game.ResolveAsync();

        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
    }

    private static TestGame Four() => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
        carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    private static CardDefinition Card(string head, string words) => CardDefinition.Creature("Fixture Source", "", 2, 8)
        .WithAbility(TriggerProductGame.Frame(head, words)).Build();

    private static void Source(TestGame game, string words) => Put(game, game.Alice, Card(End, words));

    private static Permanent Put(TestGame game, Player owner, CardDefinition definition) =>
        (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition, owner));

    private static Permanent Land(TestGame game, Player owner) => Put(game, owner, CardDefinition.Land("Fixture Land").Build());

    // Alice's turn: the change is made in the main phase, or while the ability waits in the end step.
    private static async Task AtEndOfTurn(TestGame game, Action change, bool atMain = false)
    {
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(atMain ? StepStateType.PreCombatMain : StepStateType.End, _ =>
        {
            change();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
    }
}
