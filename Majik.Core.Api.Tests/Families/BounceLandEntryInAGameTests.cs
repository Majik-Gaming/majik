using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BounceLandEntryInAGameTests
{
    [Fact]
    public async Task TwoLandsEnteringTogether_AndEachTriggerReadsTheLandsOnResolution()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var chancery = game.Place(game.Alice, "Azorius Chancery", ZoneType.Hand);
        var aqueduct = game.Place(game.Alice, "Dimir Aqueduct", ZoneType.Hand);
        var triggered = game.Record<TriggeredAbilityTriggeredEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueFromBattlefield(lands =>
        {
            lands.Should().BeEquivalentTo([chancery, aqueduct]);
            return aqueduct;
        });
        game.Script(game.Alice).QueueFromBattlefield(_ => throw new InvalidOperationException("one land is left: nothing to choose"));

        using (game.Game.EnterScope())
        {
            var ctx = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
            await game.Services.Zones.MoveCardsToAsync(
                [new(chancery, ZoneType.Battlefield), new(aqueduct, ZoneType.Battlefield)], ctx);
        }

        game.Alice.Zones.Battlefield.GetCards().Should().BeEquivalentTo([chancery, aqueduct]);
        await game.ResolveAsync();

        triggered.Select(e => e.Ability.Source).Should().BeEquivalentTo([chancery, aqueduct],
            "Rule 603.3b stacks both triggers");
        moves.Where(e => e.ToZone == ZoneType.Hand).Select(e => e.Card).Should().Equal([aqueduct, chancery],
            "Rule 608.2d: the second trigger finds only the remaining land");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StolenSource_LeavesItsTriggerWithTheOriginalController(bool leaves)
    {
        using var game = new TestGame();
        var borrowed = ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, "Forest");
        var island = game.Place(game.Alice, "Island");
        var source = (Permanent)await game.EnterAsync(game.Alice, "Gruul Turf");
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Stack.GetAll().Should().ContainSingle();
        source.ChangeController(game.Bob);
        if (leaves) game.Leave(source, ZoneType.Exile);
        game.Script(game.Alice).QueueFromBattlefield(lands =>
        {
            lands.Should().BeEquivalentTo([borrowed, island]);
            return borrowed;
        });

        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().Equal([borrowed], "Rule 400.3 returns it to its owner");
        game.Alice.Zones.Battlefield.GetCards().Should().Equal([island]);
        game.Bob.Zones.Battlefield.GetCards().Should().Equal(leaves ? [] : [source]);
    }

    [Fact]
    public async Task ADepartingOwnerTakesTheirLandOutOfThePendingChoice()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var borrowed = ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, "Forest");
        var island = game.Place(game.Alice, "Island");
        var source = await game.EnterAsync(game.Alice, "Gruul Turf");
        using (game.Game.EnterScope())
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            game.Game.Leave(game.Bob, LeaveReason.Conceded);
        }
        game.Script(game.Alice).QueueFromBattlefield(lands =>
        {
            lands.Should().BeEquivalentTo([island, source], "Rule 800.4a removes everything the departing player owns");
            return source;
        });

        await game.ResolveAsync();

        game.Bob.HasLost.Should().BeTrue();
        game.Alice.Zones.Hand.CardsView.Should().Equal([source]);
        game.Players.SelectMany(seat => seat.Zones.Hand.CardsView).Should().NotContain(borrowed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotReturnsTheSameLandWithADifferentHiddenLibrary(bool useBotSeat)
    {
        var returned = new List<string>();
        foreach (var reverse in new[] { false, true })
        {
            string[] deck = reverse ? ["Forest", "Grizzly Bears"] : ["Grizzly Bears", "Forest"];
            using var game = new TestGame(alice: new(Deck: deck));
            game.SetAgent(game.Alice, useBotSeat ? BotSeat.Create(game.Alice, "Default", 7) : new HeuristicBotAgent());
            game.SetTurn(game.Bob);
            game.Place(game.Alice, "Forest");
            var moves = game.Record<CardMovedEvent>();
            await game.EnterAsync(game.Alice, "Gruul Turf");
            await game.ResolveAsync();

            returned.Add(moves.Should().ContainSingle(move => move.ToZone == ZoneType.Hand).Which.Card.Name);
            game.Alice.Zones.Battlefield.CardsView.Should().ContainSingle();
        }
        returned.Distinct().Should().ContainSingle("hidden library order does not change the choice");
    }

    [Fact]
    public async Task BloodMoon_RemovesTheTappedEntryAndTheReturnTrigger()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Blood Moon");
        var land = (Permanent)await game.EnterAsync(game.Alice, "Gruul Turf");
        await game.ResolveAsync();

        land.IsTapped.Should().BeFalse("Rules 305.7 and 614.12 apply Blood Moon as the land enters");
        game.Alice.Zones.Battlefield.GetCards().Should().Equal([land]);
        EffectiveManaAbilities.For(land, game.Services.Effects, game.Alice).Should().ContainSingle()
            .Which.ManaGenerated.Red.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrimevalTitan_PutsBounceLandOntoBattlefield_AndBothEntryAbilitiesSeeIt(bool withAmulet)
    {
        using var game = new TestGame(alice: new(Deck: ["Simic Growth Chamber"]));
        var forest = game.Place(game.Alice, "Forest");
        var chamber = (Permanent)game.Alice.Zones.Library.GetCards().Single();
        if (withAmulet) game.Place(game.Alice, "Amulet of Vigor");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueLibraryPick(_ => chamber);
        game.Script(game.Alice).QueueFromBattlefield(forest);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        bool? tappedWhenEntering = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == chamber && move.ToZone == ZoneType.Battlefield)
                tappedWhenEntering = chamber.IsTapped;
        });

        await game.EnterAsync(game.Alice, "Primeval Titan");
        await game.ResolveAsync();

        tappedWhenEntering.Should().BeTrue();
        fired.Should().ContainSingle(e => e.Ability.Source == chamber);
        fired.Count(e => e.Ability.Source is ICard { Name: "Amulet of Vigor" }).Should().Be(withAmulet ? 1 : 0);
        chamber.Zone.Should().Be(ZoneType.Battlefield);
        chamber.IsTapped.Should().Be(!withAmulet);
        game.Alice.Zones.Hand.GetCards().Should().Contain(forest);
    }
}
