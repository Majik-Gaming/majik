using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Plays real activations, including a fixture that isolates the Hub's printed symbol.")]
public sealed partial class StationActivationCardsInAGameTests
{
    private const string Crusher = "Debris Field Crusher";
    private const string Kavaron = "Kavaron, Memorial World";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Crusher, 4)]
    public async Task CrusherPaysForItsPumpOnlyAtEightChargeCounters(int seats)
    {
        Assert.Null(CardImplementation.RefusalOf(Crusher));
        using var game = Table.New(deck: ["Wastes", "Wastes", "Wastes"], atLeast: seats);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var ship = (Permanent)game.Place(game.Alice, Crusher, ZoneType.Hand);
        game.Place(game.Alice, "Glorious Anthem");
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([target]);
        game.AddMana(game.Alice, "4R");
        Assert.True(await game.CastAsync(game.Alice, ship));
        await game.ResolveAsync();
        Assert.Equal(3, Assert.Single(damage, hit => hit.SourceCard == ship && hit.TargetCard == target).Amount);
        Assert.Equal(ZoneType.Graveyard, target.Zone);

        ship.Counters.Add(CounterType.Charge, 7);
        Assert.Null(UnderSymbol(ship));
        Assert.False(ship.IsEffectivelyCreature());
        var pilot = (Permanent)game.Place(game.Alice, "Ornithopter");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(ship.Abilities.OfType<ActivatedAbility>(),
            candidate => candidate.Definition is Definitions.ActivatedAbilityDef frame && Station.Is(frame))));
        await game.ResolveAsync();
        Assert.True(pilot.IsTapped);
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((2, 6), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        var ability = Assert.IsType<ActivatedAbility>(UnderSymbol(ship));
        Assert.NotNull(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotActivate(ability));
        game.AddMana(game.Alice, "1R");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        ship.Counters.Remove(CounterType.Charge, 1);
        Assert.Null(UnderSymbol(ship));
        await game.ResolveAsync();
        ship.Counters.Add(CounterType.Charge, 1);
        Assert.Equal((4, 6), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));

        ship.Counters.Remove(CounterType.Charge, 1);
        Assert.Null(UnderSymbol(ship));
        Assert.False(ship.IsEffectivelyCreature());
        game.AddMana(game.Alice, "1R");
        Assert.NotNull(new OfferDryRun(game.Context(game.Alice), game.Services.Effects).WhyNotActivate(ability));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Kavaron, 4)]
    public async Task KavaronCreatesTheRobotBeforeGivingItsCreaturesPowerAndHaste(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var planet = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(you, Kavaron));
        Assert.True(planet.IsTapped);
        planet.Untap();
        Assert.True(await game.ActAsync(you, new Majik.Core.Players.Agents.PriorityAction.ActivateManaAbility(planet, Assert.Single(planet.Abilities.OfType<IManaAbility>()))));
        Assert.Equal(1, you.ManaPool.Total);
        planet.Untap();

        var firstPilot = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Craw Wurm"));
        var secondPilot = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Craw Wurm"));
        var station = Assert.Single(planet.Abilities.OfType<ActivatedAbility>(), ability =>
            ability.Definition is Definitions.ActivatedAbilityDef frame && Station.Is(frame));
        foreach (var pilot in new[] { firstPilot, secondPilot })
        {
            Assert.Null(UnderSymbol(planet));
            if (ReferenceEquals(pilot, firstPilot)) game.Script(you).QueueChoice(_ => [pilot]);
            Assert.True(await game.ActivateAsync(you, station));
            await game.ResolveAsync();
            Assert.True(pilot.IsTapped);
        }

        var land = game.Place(you, "Mountain");
        var foe = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Hill Giant"));
        game.AddMana(you, "1");
        game.Script(you).QueueChoice(_ => [land]);
        Assert.True(await game.ActivateAsync(you, Assert.IsType<ActivatedAbility>(UnderSymbol(planet))));
        await game.ResolveAsync();

        Assert.True(planet.IsTapped);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(0, you.ManaPool.Total);
        Assert.Equal(12, planet.Counters.Count(CounterType.Charge));
        var robot = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        Assert.True(robot.HasType(Majik.Core.Cards.Types.CardType.Artifact));
        Assert.Equal((3, 2), (robot.GetEffectivePower(), robot.GetEffectiveToughness()));
        Assert.True(robot.HasEffectiveKeyword("Haste"));
        Assert.Equal(7, firstPilot.GetEffectivePower());
        Assert.True(firstPilot.HasEffectiveKeyword("Haste"));
        Assert.Equal(3, foe.GetEffectivePower());
        Assert.False(foe.HasEffectiveKeyword("Haste"));
    }

    internal static Task PlayPrintedActivation(string name, int seats) => name switch
    {
        Crusher => new StationActivationCardsInAGameTests().CrusherPaysForItsPumpOnlyAtEightChargeCounters(seats),
        Kavaron => new StationActivationCardsInAGameTests().KavaronCreatesTheRobotBeforeGivingItsCreaturesPowerAndHaste(seats),
        _ => throw new InvalidOperationException($"No station activation game for {name}."),
    };
}
