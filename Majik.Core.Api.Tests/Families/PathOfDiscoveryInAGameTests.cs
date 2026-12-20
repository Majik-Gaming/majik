using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ControlledCreatureEntryExploreFamily.FamilyName)]
public sealed partial class PathOfDiscoveryInAGameTests
{
    private const string Path = "Path of Discovery";
    private const string Family = "line." + ControlledCreatureEntryExploreFamily.FamilyName;
    private const string Partition = ControlledCreatureEntryExploreFamily.Partition;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Path;

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline_ThroughTheDefinition() =>
        ProofRunner.For(new ControlledCreatureEntryExploreProof()).Baseline(
            new LineReading(ControlledCreatureEntryExploreFamily.FamilyName, Partition));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Path, 0)]
    public async Task StrictDeckConstructionInstallsTheAbilityOnTheNamedEnchantment(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Path], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Deck: [Path, "Forest", "Grizzly Bears"]);
        using var game = new TestGame(alice: seats == 2 ? deck : null,
            carol: seats == 4 ? new() : null, dave: seats == 4 ? deck : null, playersGame: true);
        var controller = seats == 4 ? game.Players[^1] : game.Alice;
        game.SetTurn(controller);
        var path = controller.Zones.Library.CardsView.Single(card => card.Name == Path);
        var entrant = controller.Zones.Library.CardsView.Single(card => card.Name == "Grizzly Bears");
        game.Services.Zones.MoveCard(path, ZoneType.Library, ZoneType.Hand);
        game.Services.Zones.MoveCard(entrant, ZoneType.Library, ZoneType.Hand);
        game.AddMana(controller, "3G");
        Assert.True(await game.CastAsync(controller, path));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, path.Zone);
        Assert.Single(((Permanent)path).Abilities.OfType<TriggeredAbility>());

        game.AddMana(controller, "1G");
        Assert.True(await game.CastAsync(controller, entrant));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, entrant.Zone);
        Assert.Equal("Forest", Assert.Single(controller.Zones.Hand.CardsView).Name);
    }

    [Fact]
    public async Task AControlledEntrantPubliclyRevealsBeforeReceivingItsCounter()
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest"]), carol: new());
        game.Place(game.Alice, Path);
        var entrant = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var top = game.Alice.Zones.Library.CardsView[0];
        var reveals = game.Record<CardRevealedEvent>();
        var explores = game.Record<CreatureExploredEvent>();
        var visibleBeforeCounter = new List<(bool Public, int Counters)>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(reveal =>
            visibleBeforeCounter.Add((game.Players.All(player => HiddenZoneReveals.GrantsSight(reveal.Card, player)),
                ExploreCounters(entrant))));
        game.Script(game.Alice).QueueExploreKeepOnTop(false);

        await game.EnterAsync(game.Alice, entrant);
        await game.ResolveAsync();

        Assert.Same(top, Assert.Single(reveals).Card);
        Assert.Equal((true, 0), Assert.Single(visibleBeforeCounter));
        var explored = Assert.Single(explores);
        Assert.Same(entrant, explored.Creature);
        Assert.Equal(entrant.Ref, explored.ExploredObject);
        Assert.Same(game.Alice, explored.Controller);
        Assert.Equal(ZoneType.Graveyard, top.Zone);
        Assert.Equal(1, ExploreCounters(entrant));
        Assert.Equal("Forest", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task AStillPresentEntrantExploresForItsNewController()
    {
        using var game = new TestGame(new(Deck: ["Island"]), new(Deck: ["Hill Giant"]), carol: new());
        await ScenarioKit.PutReplacement(game, game.Bob, "Vorinclex, Monstrous Raider");
        var source = (Permanent)game.Place(game.Alice, Path);
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(game.Alice, firing.Controller);
        var reveals = game.Record<CardRevealedEvent>();
        var explores = game.Record<CreatureExploredEvent>();
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        game.Services.Effects.Register(ControlEffects.Gain(entrant, game.Bob));
        game.Script(game.Bob).QueueExploreKeepOnTop(false);

        await game.ResolveAsync();

        var revealed = Assert.Single(reveals);
        Assert.Null(revealed.Viewers);
        Assert.Equal(ZoneType.Library, revealed.From);
        Assert.Same(game.Bob, revealed.Player);
        Assert.Same(revealed.Card, Assert.Single(game.Bob.Zones.Graveyard.CardsView));
        Assert.Same(game.Bob, Assert.Single(explores).Controller);
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
        Assert.Equal(2, ExploreCounters(entrant));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatExploresOnlyForItsEffectiveCreatureEntrants()
    {
        using var game = new TestGame(new(Deck: ["Island"]), carol: new(Deck: ["Forest"]));
        var source = (Permanent)game.Place(game.Carol, Path);
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.EnterAsync(game.Carol, "Mind Stone");
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);

        var entrant = (Permanent)game.Place(game.Carol, "Forest", ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var explores = game.Record<CreatureExploredEvent>();
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Land)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
            new LayerPart.PtSet(PtFormula.Of(2, 2))), Layer.Type, source));
        await game.EnterAsync(game.Carol, entrant);
        await game.ResolveAsync();

        Assert.Same(game.Carol, Assert.Single(reveals).Player);
        Assert.Equal(entrant.Ref, Assert.Single(explores).ExploredObject);
        Assert.Equal("Forest", Assert.Single(game.Carol.Zones.Hand.CardsView).Name);
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ACopyExploresSeparatelyForEachOfItsControllersSimultaneousEntrants()
    {
        using var game = new TestGame(new(Deck: ["Island"]), carol: new(Deck: ["Forest", "Mountain"]));
        var source = (Permanent)game.Place(game.Alice, Path);
        var copy = Assert.Single(TokenFactory.CreateCopies(source, game.Carol, zones: game.Services.Zones));
        var reveals = game.Record<CardRevealedEvent>();
        var explores = game.Record<CreatureExploredEvent>();
        var entrants = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec("Saproling Token", 1, 1),
            game.Carol, count: 2, game.Services.Zones, game.Services.Replacements);
        var firings = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().ToArray();
        Assert.Equal(2, firings.Length);
        Assert.All(firings, firing => Assert.Equal(copy.Ref, firing.SourceObject));
        game.Script(game.Carol).QueueTriggerOrder(firings);

        await game.ResolveAsync();

        Assert.Equal(["Forest", "Mountain"], reveals.Select(reveal => reveal.Card.Name));
        Assert.Equal(2, explores.Count);
        Assert.All(entrants, entrant => Assert.Contains(explores, explored => explored.ExploredObject == entrant.Ref));
        Assert.All(entrants, entrant => Assert.Equal(0, ExploreCounters(entrant)));
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ForksKeepTheDepartedEntrantAndItsLastController(bool stacked)
    {
        using var game = new TestGame(new(Deck: ["Island"]), new(Deck: ["Hill Giant", "Forest"]), carol: new());
        var source = game.Place(game.Alice, Path);
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var named = entrant.Ref;
        if (stacked)
        {
            using var scope = game.Game.EnterScope();
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        }
        game.Services.Effects.Register(ControlEffects.Gain(entrant, game.Bob));
        ScenarioKit.Leave(game, entrant, ZoneType.Exile);
        ScenarioKit.Leave(game, source);
        game.Services.Zones.MoveCard(entrant, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
        Assert.NotEqual(named, entrant.Ref);
        game.Script(game.Bob).QueueExploreKeepOnTop(false);
        var parent = Fork(game.Game, game.Bob.Id);
        var child = Fork(parent.Game, game.Bob.Id);
        foreach (var fork in new[] { child, parent })
        {
            Assert.True(fork.State.IsComplete);
            var bob = fork.Game.Players[1];
            var incarnation = (Permanent)fork.Game.Players[2].Zones.Battlefield.CardsView.Single();
            var firing = Assert.IsType<TriggeredAbility>(stacked ? fork.Game.Services.Stack.Top
                : Assert.Single(fork.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Same(fork.Game.Players[0], firing.Controller);
            Assert.Same(incarnation, firing.TriggeringObject!.Card);
            Assert.Equal(named, firing.TriggeringObject.Object);
            var explored = new List<CreatureExploredEvent>();
            fork.Game.Services.EventBus.Subscribe<CreatureExploredEvent>(explored.Add);
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
            CheckDeparted(incarnation, named, bob, Assert.Single(explored));
            Assert.Equal("Hill Giant", game.Bob.Zones.Library.CardsView[0].Name);
        }
        var liveExplored = game.Record<CreatureExploredEvent>();
        await game.ResolveAsync();
        CheckDeparted(entrant, named, game.Bob, Assert.Single(liveExplored));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ReplacementDoublesTheCounterWhileTheChosenCardStaysOnTop()
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest"]));
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Place(game.Alice, Path);
        var library = game.Alice.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueExploreKeepOnTop(true);
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");

        await game.ResolveAsync();

        Assert.Same(library[0], Assert.Single(reveals).Card);
        Assert.Equal(library, game.Alice.Zones.Library.CardsView);
        Assert.False(HiddenZoneReveals.GrantsSight(library[0], game.Bob));
        Assert.Equal(2, ExploreCounters(entrant));
    }

    [Fact]
    public async Task AnEmptyLibraryStillProducesOneExploreAndOneCounter()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Path);
        var reveals = game.Record<CardRevealedEvent>();
        var explores = game.Record<CreatureExploredEvent>();
        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");

        await game.ResolveAsync();

        Assert.Empty(reveals);
        Assert.Null(Assert.Single(explores).RevealedCard);
        Assert.Equal(1, ExploreCounters(entrant));
    }

    [Theory]
    [InlineData("Whenever another creature you control enters, it explores.")]
    [InlineData("Whenever one or more creatures you control enter, they explore.")]
    [InlineData("Whenever a creature you control enters, it may explore.")]
    [InlineData("Whenever an artifact you control enters, it explores.")]
    [InlineData("Creatures you control have “Whenever a creature you control enters, it explores.”")]
    public void DifferentConditionsAndGrantedTextAreOutsideTheFamily(string wording)
    {
        var host = new CardEntity { Name = "Discovery fixture", TypeLine = "Enchantment", Layout = "normal", OracleText = wording };
        var family = new ControlledCreatureEntryExploreFamily();
        Assert.All(PrintedLines.Of(host), occurrence => Assert.Null(family.Read(host, occurrence)));
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game, Guid choosingPlayer) =>
        SandboxGame.From(game.Players, new GameRandom(1), player =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            if (player.Id == choosingPlayer) agent.QueueExploreKeepOnTop(false);
            return agent;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static void CheckDeparted(Permanent stillPresent, ObjectRef named, Player controller,
        CreatureExploredEvent explored)
    {
        Assert.Equal(named, explored.ExploredObject);
        Assert.Same(controller, explored.Controller);
        Assert.Equal("Hill Giant", Assert.Single(controller.Zones.Graveyard.CardsView).Name);
        Assert.Equal("Forest", Assert.Single(controller.Zones.Library.CardsView).Name);
        Assert.Equal(0, ExploreCounters(stillPresent));
    }

    private static int ExploreCounters(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);
}
