using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryCountersInAGameTests
{
    private const string Scott = "Chief Montgomery Scott";
    private const string War = "The First Tyrannic War";
    private const string Ship = "Galvanizing Sawship";
    private const string Entry = "you may put a creature or Spacecraft card from your hand onto the battlefield";
    private const string Qualified = Entry + ". It enters with X additional +1/+1 counters on it if it's a creature"
        + " and X additional charge counters on it if it's a Spacecraft, where X is the number of differently named lands you control";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScottEntersAndPutsAZeroToughnessCreatureInWithCounters(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)await ScenarioKit.Cast(game, you, Scott, "2GU");
        await game.ResolveAsync();

        game.Place(you, "Forest");
        game.Place(you, "Forest");
        game.Place(you, "Island");
        game.Place(game.Bob, "Mountain");
        var watch = CardDefinition.Creature("Counter Watcher Fixture", "{2}", 2, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.ObjectEnters(TriggerPlayer.You,
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasCounters(CounterType.PlusOnePlusOne, 2)),
                new EffectDef.Draw(QuantityDef.Of(1)))).Build();
        game.Place(you, DefinitionBuild.Build(watch, you));
        var serpent = (Permanent)game.Place(you, "Stonecoil Serpent", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        int? countersOnArrival = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == serpent && move.ToZone == ZoneType.Battlefield)
                countersOnArrival = serpent.Counters.Count(CounterType.PlusOnePlusOne);
        });

        await PutWithScott(game, source, serpent);

        Assert.Equal(ZoneType.Battlefield, serpent.Zone);
        Assert.Equal(2, countersOnArrival);
        Assert.Equal(2, serpent.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Single(draws);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(2, 4)]
    [InlineData(4, 2)]
    [InlineData(4, 3)]
    [InlineData(4, 4)]
    public async Task ChargeCountersEnableStationWithoutQualifyingTheShipForItsOwnGrowth(int seats, int lands)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scott);
        StockLands(game, lands);
        var ship = (Permanent)game.Place(you, Ship, ZoneType.Hand);
        var pilot = (Permanent)game.Place(you, "Llanowar Elves");

        await PutWithScott(game, source, ship);

        Assert.Equal(lands, ship.Counters.Count(CounterType.Charge));
        Assert.Equal(0, ship.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(lands >= 3, ship.IsEffectivelyCreature());
        Assert.Equal(lands >= 3, ship.HasEffectiveKeyword("Flying"));
        if (lands == 2)
        {
            var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>(),
                a => a.Definition is ActivatedAbilityDef frame && Station.Is(frame));
            game.Script(you).QueueChoice(_ => [pilot]);
            Assert.True(await game.ActivateAsync(you, station));
            await game.ResolveAsync();
            Assert.True(pilot.IsTapped);
        }
        Assert.Equal(Math.Max(3, lands), ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((6, 5), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, "Doubling Season", 4, 4, ZoneType.Battlefield)]
    [InlineData(4, "Doubling Season", 4, 4, ZoneType.Battlefield)]
    [InlineData(2, "Hardened Scales", 3, 2, ZoneType.Battlefield)]
    [InlineData(4, "Hardened Scales", 3, 2, ZoneType.Battlefield)]
    [InlineData(2, "Solemnity", 0, 0, ZoneType.Battlefield)]
    [InlineData(4, "Solemnity", 0, 0, ZoneType.Battlefield)]
    [InlineData(2, "Containment Priest", 0, 0, ZoneType.Exile)]
    [InlineData(4, "Containment Priest", 0, 0, ZoneType.Exile)]
    public async Task BothKindsGoThroughTheirOwnCounterReplacements(int seats, string replacement,
        int growth, int charge, ZoneType destination)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scott);
        game.Place(you, replacement);
        StockLands(game, 2);
        var definition = CardDefinition.Creature("Creature Ship Fixture", "{3}", 2, 2).WithType(CardType.Artifact)
            .WithSubtypes(CardSubtype.Spacecraft).Build();
        var ship = (Permanent)game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var placed = game.Record<CounterAddedEvent>();

        await PutWithScott(game, source, ship);

        Assert.Equal(destination, ship.Zone);
        Assert.Equal(growth, ship.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(charge, ship.Counters.Count(CounterType.Charge));
        Assert.Equal((growth > 0 ? 1 : 0) + (charge > 0 ? 1 : 0), placed.Count);
    }

    [Theory]
    [InlineData(2, Ship, 2)]
    [InlineData(4, Ship, 2)]
    [InlineData(2, "Sol Ring", 0)]
    [InlineData(4, "Sol Ring", 0)]
    public async Task TheCopyReplacesTheCreatureCharacteristicsBeforeTheRiders(int seats, string copyOf, int charge)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scott);
        StockLands(game, 2);
        var original = game.Place(game.Bob, copyOf);
        var copier = (Permanent)game.Place(you, "Phyrexian Metamorph", ZoneType.Hand);
        game.Script(you).QueueFromPile(cards => Assert.Single(cards, card => card == original));

        await PutWithScott(game, source, copier);

        Assert.Equal(copyOf, game.Services.Effects.Compute(copier).Name);
        Assert.Equal(0, copier.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(charge, copier.Counters.Count(CounterType.Charge));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 2)]
    [InlineData(4, 0)]
    [InlineData(4, 2)]
    public async Task TheLandBeingPutInDoesNotCountItself(int seats, int lands)
    {
        using var game = Open(seats);
        var source = (Permanent)game.Place(game.Alice, Scott);
        StockLands(game, lands);
        var arbor = (Permanent)game.Place(game.Alice, "Dryad Arbor", ZoneType.Hand);

        await PutWithScott(game, source, arbor);

        Assert.Equal(ZoneType.Battlefield, arbor.Zone);
        Assert.Equal(lands, arbor.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 100)]
    public async Task AStolenSourceCanLeaveWithOneOfferForAllTheCreatures(int seats, int count)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = ScenarioKit.Steal(game, game.Bob, you, Scott);
        StockLands(game, 2);
        game.Place(game.Bob, "Mountain");
        for (var i = 1; i < count; i++)
        {
            game.Place(you, "Grizzly Bears", ZoneType.Hand);
            game.Place(you, "Forest");
        }
        var kept = game.Place(you, "Forest", ZoneType.Hand);
        var serpent = (Permanent)game.Place(you, "Stonecoil Serpent", ZoneType.Hand);
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(you).QueueFromHand(options =>
        {
            Assert.Equal(count, options.Count);
            Assert.DoesNotContain(kept, options);
            return serpent;
        });
        source.ClearSummoningSickness();
        game.AddMana(you, "6");

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        ScenarioKit.Leave(game, source);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Battlefield, serpent.Zone);
        Assert.Equal(2, serpent.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Single(log.Entries, entry => entry.Decision is ChooseOne<ICard> { Context.Reason: DecisionReason.FromHand });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheChapterReadsTheCopiedManaCost(int seats, bool hasX)
    {
        using var game = Open(seats);
        var you = game.Alice;
        game.Place(you, "Forest");
        game.Place(you, "Forest");
        var original = (Permanent)game.Place(game.Bob, hasX ? "Stonecoil Serpent" : "Grizzly Bears");
        if (hasX) original.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var clone = (Permanent)game.Place(you, "Clone", ZoneType.Hand);
        game.Script(you).QueueFromHand(clone);
        game.Script(you).QueueFromPile(cards => Assert.Single(cards, card => card == original));
        var war = EmbeddedCardRepository.Shared.GetByName(War)!;
        var first = PrintedLines.Of(war).Single(line => line.Text.StartsWith("I — ", StringComparison.Ordinal)).Text;

        await ChapterSagaGame.Cast(game, you, first);

        Assert.Equal(ZoneType.Battlefield, clone.Zone);
        Assert.Equal(original.Name, game.Services.Effects.Compute(clone).Name);
        Assert.Equal(hasX ? 2 : 0, clone.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsValueTheShipThatComesInFlying(int seats, bool shipped)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scott);
        var larger = game.Place(you, "Dawnsire, Sunstar Dreadnought", ZoneType.Hand);
        var ship = (Permanent)game.Place(you, Ship, ZoneType.Hand);
        StockLands(game, 3);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(game.Bob, Majik.Core.StateMachine.StepStateType.End);
        source.ClearSummoningSickness();
        game.AddMana(you, "6");

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, larger.Zone);
        Assert.Equal(ZoneType.Battlefield, ship.Zone);
        Assert.True(ship.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ACountedEntryUsesOneBatchAndKeepsTheZeroToughnessCreature(int seats, bool shipped)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var put = HandEntryEffectFamily.Read(Qualified)! with { MaximumCount = QuantityDef.Of(2) };
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}")), default, put, TimingDef.AnyTime);
        var fixture = CardDefinition.Artifact("Counted Entry Fixture", "{1}").WithAbility(frame).Build();
        var source = (Permanent)game.Place(you, DefinitionBuild.Build(fixture, you));
        var serpent = (Permanent)game.Place(you, "Stonecoil Serpent", ZoneType.Hand);
        var ship = (Permanent)game.Place(you, Ship, ZoneType.Hand);
        StockLands(game, 3);
        var moves = game.Record<CardMovedEvent>();
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent());
        game.AddMana(you, "1");

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();

        Assert.Equal(3, serpent.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(3, ship.Counters.Count(CounterType.Charge));
        var batch = moves.Where(move => move.ToZone == ZoneType.Battlefield).ToArray();
        Assert.Equal(2, batch.Length);
        Assert.NotNull(batch[0].Simultaneous);
        Assert.Same(batch[0].Simultaneous, batch[1].Simultaneous);
    }

    private static TestGame Open(int seats)
    {
        var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        return game;
    }

    private static void StockLands(TestGame game, int count)
    {
        foreach (var name in new[] { "Forest", "Island", "Mountain", "Plains" }.Take(count)) game.Place(game.Alice, name);
    }

    private static ActivatedAbility Ability(Permanent source) => Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
        a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.MayPutFromHand });

    private static async Task PutWithScott(TestGame game, Permanent source, ICard card)
    {
        var you = source.Controller!;
        source.ClearSummoningSickness();
        game.Script(you).QueueFromHand(card);
        game.AddMana(you, "6");
        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();
    }
}
