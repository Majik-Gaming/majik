using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using SpellOnStack = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OwnEntryCountersInAGameTests
{
    [Fact]
    [Trait("ReleaseCohort", "check")]
    public async Task MultipleKicksBelongToTheResolvingSpell()
    {
        const string name = "Everflowing Chalice";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var frame = Assert.Single(PrintedLines.Of(row)
            .Select(line => OwnEntryCountersFamily.ReadFrame(row, line.RecordText)).OfType<OwnEntryCountersDef>());
        var definition = CardDefinition.Artifact(name, "{0}").WithAbility(frame).Build();
        using var game = new TestGame(carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        var chalice = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        // Start with the cost already paid. Repeatable kicker is not offered by the cast prompt (#4859).
        game.PushSpell(game.Alice, chalice);
        chalice.SetTimesKicked(3);
        await game.ResolveAsync();
        chalice.Counters.Count(CounterType.Charge).Should().Be(3);

        game.Leave(chalice, ZoneType.Exile);
        game.MoveOntoBattlefield(game.Alice, chalice);
        chalice.Counters.Count(CounterType.Charge).Should().Be(0);
    }

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public async Task AHandCastConditionOnlyCountsTheControllersOwnHand()
    {
        const string name = "Patched Plaything";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var definition = DefinitionGenerator.GenerateReplacing(row, typeof(OwnEntryCountersInAGameTests)).Card!.Definition;
        using var game = new TestGame(carol: new(), dave: new(),
            definitions: new Dictionary<string, CardDefinition> { [name] = definition });
        var toy = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, toy));
        await game.ResolveAsync();
        toy.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(2);

        var cloudshift = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, cloudshift, toy));
        await game.ResolveAsync();
        toy.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);

        // Arrange the spell after a permission to cast somebody else's card has been used.
        var borrowed = (Creature)game.Place(game.Bob, name, ZoneType.Hand);
        game.PushSpell(game.Alice, borrowed);
        borrowed.SetWasCastFromHand(true);
        borrowed.StampCast(game.Alice.Id, duringOwnMainPhase: true);
        await game.ResolveAsync();
        borrowed.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsWaitForRaidAndPayForXAtFourSeats(bool clientBot)
    {
        using (var raid = WithBot(clientBot))
        {
            var attacker = (Creature)raid.Place(raid.Alice, "Grizzly Bears");
            attacker.ClearSummoningSickness();
            var boarders = (Creature)raid.Place(raid.Alice, "Goblin Boarders", ZoneType.Hand);
            for (var i = 0; i < 3; i++) raid.Place(raid.Alice, "Mountain");

            await raid.RunTurnAsync(raid.Alice);

            boarders.IsPresentOnBattlefield.Should().BeTrue();
            boarders.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        }

        using (var variable = WithBot(clientBot))
        {
            var elemental = (Creature)variable.Place(variable.Alice, "Ivy Elemental", ZoneType.Hand);
            for (var i = 0; i < 4; i++) variable.Place(variable.Alice, "Forest");

            await variable.RunTurnAsync(variable.Alice);

            elemental.IsPresentOnBattlefield.Should().BeTrue();
            elemental.Counters.Count(CounterType.PlusOnePlusOne).Should().BeGreaterThanOrEqualTo(3);
        }
    }

    /// <summary>CR 601.2h. The size comes from the payment, so the bots judge the cast by the colors they can spend.</summary>
    [Theory]
    [InlineData(false, "Skyrider Elf", 4)]
    [InlineData(true, "Skyrider Elf", 4)]
    [InlineData(false, "Tajuru Stalwart", 3)]
    [InlineData(true, "Tajuru Stalwart", 3)]
    public async Task BotsCastACreatureSizedByTheColorsSpent(bool clientBot, string name, int colors)
    {
        using var game = WithBot(clientBot);
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var land in new[] { "Forest", "Island", "Plains", "Swamp" }.Take(colors)) game.Place(game.Alice, land);

        await game.RunTurnAsync(game.Alice);

        card.IsPresentOnBattlefield.Should().BeTrue();
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(colors);
    }

    private static TestGame WithBot(bool clientBot)
    {
        var game = new TestGame(alice: new(Deck: ["Island"]), carol: new(), dave: new(), seed: 61412);
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Entry counters", 61412, "heuristic") : new HeuristicBotAgent());
        return game;
    }

    [Fact]
    public void TheReaderAllocatesNothingWhenTheLineHasNoEntryCounters()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Lightning Bolt")!;
        var line = PrintedLines.Of(row).Single(line => line.Number == 1);
        var family = new OwnEntryCountersFamily();
        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++) family.Read(row, line);
        }).AtMost(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task AGraveyardCountProducesOnePlacement(int creatures)
    {
        using var game = new TestGame();
        for (var i = 0; i < creatures; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var card = game.Place(game.Alice, "Golgari Raiders", ZoneType.Hand);
        var placements = game.Record<CounterAddedEvent>();

        game.MoveOntoBattlefield(game.Alice, card);
        await game.ResolveAsync();

        var seen = placements.Where(eventData => ReferenceEquals(eventData.Target, card)).Select(eventData => eventData.Amount);
        seen.Should().Equal(creatures > 0 ? [creatures] : Array.Empty<int>());
    }

    [Fact]
    public async Task SimultaneousEntrantsCountOnlyCreaturesAlreadyOnTheBattlefield()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Grizzly Bears");
        var first = (Creature)game.Place(game.Alice, "Squad Captain", ZoneType.Exile);
        var second = (Creature)game.Place(game.Alice, "Squad Captain", ZoneType.Exile);

        await game.Services.Zones.MoveCardsToAsync([new(first, ZoneType.Battlefield), new(second, ZoneType.Battlefield)],
            ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null));
        await game.ResolveAsync();

        first.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        second.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheSpellKeepsXAndABlinkedPermanentLosesIt(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, "Hardened Scales");
        var hydra = game.Place(game.Alice, "Ivy Elemental", ZoneType.Hand);
        game.AddMana(game.Alice, "5G");
        game.Script(game.Alice).QueueX(5);
        (await game.CastAsync(game.Alice, hydra)).Should().BeTrue();
        var original = Assert.IsType<SpellOnStack>(game.Services.Stack.GetAll().Single());
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Alice);
        await game.ResolveAsync();

        var body = Assert.IsAssignableFrom<Creature>(hydra);
        var token = game.Alice.Zones.Battlefield.CardsView.OfType<Creature>().Single(c => c.IsToken);
        body.GetEffectiveToughness().Should().Be(6);
        token.GetEffectiveToughness().Should().Be(6);

        var copyOfThePermanent = TokenFactory.CreateCopies(body, game.Alice, zones: game.Services.Zones).Single();
        await game.ResolveAsync();
        copyOfThePermanent.IsPresentOnBattlefield.Should().BeFalse();
        copyOfThePermanent.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);

        var cloudshift = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        (await game.CastAsync(game.Alice, cloudshift, hydra)).Should().BeTrue();
        await game.ResolveAsync();
        body.IsPresentOnBattlefield.Should().BeFalse();
        body.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData("Doubling Season", 6)]
    [InlineData("Solemnity", 0)]
    public async Task AnEntryReplacementSeesOnePlacementOfChargeCounters(string replacement, int amount)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, replacement);
        var placements = game.Record<CounterAddedEvent>();
        var magnet = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(game.Alice, "Tumble Magnet"));
        await game.ResolveAsync();

        magnet.Counters.Count(CounterType.Charge).Should().Be(amount);
        placements.Where(placement => ReferenceEquals(placement.Target, magnet)).Select(placement => placement.Amount)
            .Should().Equal(amount > 0 ? [amount] : Array.Empty<int>());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AdamantAndConvergeReadOnlyManaActuallySpent(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var copier = game.Bob!;
        var walker = (Creature)game.Place(game.Alice, "Henge Walker", ZoneType.Hand);
        game.AddMana(game.Alice, "WWW");
        Assert.True(await game.CastAsync(game.Alice, walker));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, Assert.IsType<SpellOnStack>(game.Services.Stack.GetAll().Single()), copier);
        await game.ResolveAsync();

        walker.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        ((Creature)Assert.Single(copier.Zones.Battlefield.CardsView)).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);

        var wanderer = (Creature)game.Place(game.Alice, "Woodland Wanderer", ZoneType.Hand);
        game.AddMana(game.Alice, "WUBG");
        Assert.True(await game.CastAsync(game.Alice, wanderer));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, Assert.IsType<SpellOnStack>(game.Services.Stack.GetAll().Single()), copier);
        await game.ResolveAsync();

        wanderer.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(4);
        copier.Zones.Battlefield.CardsView.OfType<Creature>().Single(c => c.Name == wanderer.Name)
            .Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReanimatedGraveTrollCountsItselfBeforeStateBasedActions(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var troll = game.Place(game.Alice, "Golgari Grave-Troll", ZoneType.Graveyard);
        var reanimate = game.Place(game.Alice, "Zombify", ZoneType.Hand);
        game.Place(game.Alice, "Hardened Scales");
        var announced = new List<int>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(added =>
        {
            if (ReferenceEquals(added.Target, troll)) announced.Add(added.Amount);
        });

        game.AddMana(game.Alice, "3B");
        (await game.CastAsync(game.Alice, reanimate, troll)).Should().BeTrue();
        await game.ResolveAsync();

        var permanent = Assert.IsAssignableFrom<Permanent>(troll);
        permanent.IsPresentOnBattlefield.Should().BeTrue();
        permanent.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        announced.Should().Equal(2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReanimationUnderAnotherControllerUsesTheirGraveyard(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var troll = game.Place(game.Bob, "Golgari Grave-Troll", ZoneType.Graveyard);
        game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        game.MoveOntoBattlefield(game.Alice, troll);
        await game.ResolveAsync();

        var permanent = Assert.IsAssignableFrom<Creature>(troll);
        permanent.Controller.Should().BeSameAs(game.Alice);
        permanent.GetEffectiveToughness().Should().Be(1);
    }
}
