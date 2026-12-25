using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 702.184 and 722 on the printed cards together: every station card with a definition compared through the layer
/// shadow below, at and above each number and with its abilities lost before and after; a printed ship stationed twice
/// and attacking; a copy; a commander that is a Spacecraft; and its controller leaving with the ability on the stack.
/// </summary>
[Trait("Category", "Guard")]
[OwnCardRows("layers, a copy, a commander and a player leaving")]
public sealed class StationCardsWholeInAGameTests
{
    private static IEnumerable<string> Cards() => 
        typeof(CardDefinition).Assembly.GetTypes().Select(DefinitionGenerator.CardOfGenerated).OfType<string>()
            .Where(name => PrintedLines.IsStation(EmbeddedCardRepository.Shared.GetByName(name)?.OracleText))
            .Order(StringComparer.Ordinal);

    public static TheoryData<string> StationCards() => [.. Cards()];

    // CR 603.6a, 722.2: the entry ability of each ship with and without its target, and the symbol's number from one counter
    // below, at it and back below.
    [Theory]
    [InlineData("Pinnacle Kill-Ship", 2, true)]
    [InlineData("Pinnacle Kill-Ship", 2, false)]
    [InlineData("Pinnacle Kill-Ship", 4, true)]
    [InlineData("Pinnacle Kill-Ship", 4, false)]
    [InlineData("Uthros Scanship", 2, false)]
    [InlineData("Uthros Scanship", 4, false)]
    public async Task APrintedShipsEntryAbilityAndItsSymbolNumber(string name, int seats, bool targets)
    {
        var library = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]);
        using var game = new TestGame(library, carol: seats == 4 ? new TestSeat() : null,
            dave: seats == 4 ? new TestSeat() : null);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "{U}{U}{C}{C}{C}{C}{C}");
        if (name == "Pinnacle Kill-Ship") game.Script(game.Alice).QueueTargets(targets ? [bears] : []);
        var drawn = game.Alice.Zones.Library.GetCards().Count();

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(targets ? ZoneType.Graveyard : ZoneType.Battlefield);
        if (name == "Uthros Scanship")
        {
            game.Alice.Zones.Library.GetCards().Count().Should().Be(drawn - 2);
            game.Alice.Zones.Hand.GetCards().Should().ContainSingle("two drawn, one discarded");
            game.Alice.Zones.Graveyard.GetCards().Should().ContainSingle();
        }

        var ship = (Permanent)card;
        var number = name == "Pinnacle Kill-Ship" ? 7 : 8;
        foreach (var count in new[] { number - 1, number, number - 1 })
        {
            var delta = count - ship.Counters.Count(CounterType.Charge);
            if (delta < 0) ship.Counters.Remove(CounterType.Charge, -delta);
            else ship.Counters.Add(CounterType.Charge, delta);
            ship.IsEffectivelyCreature().Should().Be(count >= number, $"{name} at {count}");
            ship.HasEffectiveKeyword("Flying").Should().Be(count >= number, $"{name} at {count}");
        }
    }

    // A station card is claimed by its symbol's family only once it has a definition, so no record and no other guard
    // names one that is read whole and has none (majik.project: cards read whole that have no definition).
    [Fact]
    public void EveryStationCardReadWholeHasItsDefinition() =>
        EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => PrintedLines.IsStation(row.OracleText) && !EmbeddedCardRepository.HasFactory(row.Name)
                && DefinitionGenerator.Generate(row).Card is not null)
            .Select(row => row.Name)
            .Should().BeEmpty("run `dotnet run --project Majik.Console -- generate-definitions --card <name>` and write the records");

    [Theory]
    [MemberData(nameof(StationCards))]
    public void Rule613_TheLayerShadowAgreesBelowAtAndAboveEachNumber(string name)
    {
        foreach (var silencedFirst in new[] { true, false })
        {
            using var game = new TestGame();
            var silencer = (Permanent)game.Place(game.Bob, "Mox Sapphire");
            var numbers = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0].Abilities.OfType<StationSymbolDef>()
                .Select(symbol => symbol.Counters).Order().ToList();
            void Silence() => game.Services.Effects.Register(
                AbilityEffects.PermanentsLoseAll(silencer, ObjectFilter.Is(CardType.Creature)));
            if (silencedFirst) Silence();
            var ship = (Permanent)game.Place(game.Alice, name);
            var creature = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0].Abilities.OfType<StationSymbolDef>()
                .Single(s => s.Creature is not null).Counters;

            foreach (var count in numbers.SelectMany(n => new[] { n - 1, n, n + 1 }))
            {
                ship.Counters.Add(CounterType.Charge, count - ship.Counters.Count(CounterType.Charge));
                ship.IsEffectivelyCreature().Should().Be(count >= creature, $"{name} at {count}");
                LayerShadow.Compare(game.Game).Should().BeEmpty($"{name} at {count}, silenced first: {silencedFirst}");
            }
            if (!silencedFirst) Silence();
            ship.IsEffectivelyCreature().Should().BeTrue("the creature part starts in layer 4 (CR 613.6)");
            LayerShadow.Compare(game.Game).Should().BeEmpty($"{name}, silenced first: {silencedFirst}");
        }
    }

    // The first Giant puts 3 counters on a 6/5 that is a creature from 3, the second 3 more.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule702_184a_APrintedShipIsStationedTwiceAndAttacks(int seats)
    {
        var alice = new Seat(Battlefield: ["Galvanizing Sawship", "Hill Giant", "Hill Giant"]);
        var table = seats == 2
            ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var ship = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.Name == "Galvanizing Sawship");
        table.Attack.Add(ship.InstanceId);
        table.ChoiceAnswer = prompt => new ChoiceCommand(prompt.ChoiceView!.Kind, [prompt.Candidates!.First().InstanceId]);
        var counts = new List<int>();

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || live.CurrentPhase != StateMachine.StepStateType.PreCombatMain
                || table.StackCount > 0 || live.LiveStack.BeingCast.Count > 0) return null;
            var now = ship.Counters.Count(CounterType.Charge);
            if (counts.LastOrDefault(-1) != now) counts.Add(now);
            var station = prompt.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == ship.InstanceId);
            return station is null ? null : new ActivateAbilityCommand(ship.InstanceId, station.AbilityId);
        });

        table.Problems.Should().BeEmpty();
        counts.Should().Equal(0, 3, 6);
        ship.IsEffectivelyCreature().Should().BeTrue();
        live.Seats.Sum(seat => seat.LifeTotal).Should().Be(20 * seats - 6, "the 6/5 flying haste ship hit one opponent");
    }

    // CR 707.2: the symbols are copiable, the counters are not.
    [Fact]
    public void Rule707_2_ACopyOfAPrintedShipIsNoCreatureUntilItHasItsOwnCounters()
    {
        using var game = new TestGame();
        var ship = (Permanent)game.Place(game.Alice, "Lumen-Class Frigate");
        ship.Counters.Add(CounterType.Charge, 12);
        var copy = (Permanent)game.Place(game.Alice, "Mox Sapphire");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, ship);

        copy.IsEffectivelyCreature().Should().BeFalse();
        copy.Abilities.OfType<ActivatedAbility>().Should().ContainSingle();
        copy.Counters.Add(CounterType.Charge, 12);
        copy.IsEffectivelyCreature().Should().BeTrue();
        copy.HasEffectiveKeyword("Lifelink").Should().BeTrue();
        (copy.GetEffectivePower(), copy.GetEffectiveToughness()).Should().Be((4, 6), "the other frigate's 2+ reaches it");
        LayerShadow.Compare(game.Game).Should().BeEmpty();
    }

    // CR 903.3, 903.9: a legendary Spacecraft is a commander, and goes back to the command zone when it dies.
    [Fact]
    public async Task Rule903_3_ALegendarySpacecraftIsACommanderInAFourSeatGame()
    {
        const string commander = "U.S.S. Cerritos, Following Up";
        var seats = new TestSeat?[4].Select(_ => new TestSeat(Commanders: [commander], Deck: ["Wastes", "Wastes"])).ToArray();
        using var game = new TestGame(seats[0], seats[1], seats[2], format: GameFormat.Commander, dave: seats[3],
            playersGame: true);
        DeckValidator.CanBeCommander(EmbeddedCardRepository.Shared.GetByName(commander)!).Should().BeTrue();
        CardPlayability.NotPlayableIn([commander], EmbeddedCardRepository.Shared, 4).Should().BeEmpty();
        var card = game.CommandersOf(game.Alice).Single();
        game.AddMana(game.Alice, "{C}{C}{C}{C}{C}");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Officer Token").Should().Be(2);
        var ship = (Permanent)card;
        ship.Counters.Add(CounterType.Charge, 6);
        ship.IsEffectivelyCreature().Should().BeTrue();

        game.Script(game.Alice).QueueYesNo(true);
        game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Graveyard);
        game.CheckStateBasedActions();

        card.Zone.Should().Be(ZoneType.Command);
    }

    // CR 800.4a: the ability on the stack and the ship leave with their controller.
    [Fact]
    public async Task Rule800_4a_TheControllerLeavesWithStationOnTheStack()
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        var ship = (Permanent)game.Place(game.Alice, "Galvanizing Sawship");
        game.Place(game.Alice, "Hill Giant");
        var station = ship.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Alice, station)).Should().BeTrue();

        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        game.CheckStateBasedActions();
        await game.ResolveAsync();

        game.Services.Stack.Count.Should().Be(0);
        ship.Counters.Count(CounterType.Charge).Should().Be(0);
        ship.Zone.Should().NotBe(ZoneType.Battlefield);
    }
}
