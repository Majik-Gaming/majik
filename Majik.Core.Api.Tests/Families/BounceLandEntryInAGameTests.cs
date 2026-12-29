using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BounceLandEntryInAGameTests
{
    [Fact]
    public async Task TwoLandsEnteringTogether_AndEachTriggerChoosesOnResolution()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var chancery = game.Place(game.Alice, "Azorius Chancery", ZoneType.Hand);
        var aqueduct = game.Place(game.Alice, "Dimir Aqueduct", ZoneType.Hand);
        var triggered = game.Record<TriggeredAbilityTriggeredEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueFromBattlefield(lands =>
        {
            lands.Should().BeEquivalentTo([chancery, aqueduct]);
            return chancery;
        });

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
        moves.Where(e => e.ToZone == ZoneType.Hand).Select(e => e.Card).Should().Equal([chancery, aqueduct],
            "Rule 608.2d chooses again with only the remaining land");
    }

    [Fact]
    public async Task StolenSource_LeavesItsTriggerWithTheOriginalController()
    {
        using var game = new TestGame();
        var borrowed = ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, "Forest");
        var island = game.Place(game.Alice, "Island");
        var source = (Permanent)await game.EnterAsync(game.Alice, "Gruul Turf");
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        game.Services.Stack.GetAll().Should().ContainSingle();
        source.ChangeController(game.Bob);
        game.Script(game.Alice).QueueFromBattlefield(lands =>
        {
            lands.Should().BeEquivalentTo([borrowed, island]);
            return borrowed;
        });

        await game.ResolveAsync();

        game.Bob.Zones.Hand.GetCards().Should().Equal([borrowed], "Rule 400.3 returns it to its owner");
        game.Alice.Zones.Battlefield.GetCards().Should().Equal([island]);
        game.Bob.Zones.Battlefield.GetCards().Should().Equal([source]);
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
