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

    internal static Task PlayPrintedActivation(string name, int seats) => name == Crusher
        ? new StationActivationCardsInAGameTests().CrusherPaysForItsPumpOnlyAtEightChargeCounters(seats)
        : throw new InvalidOperationException($"No station activation game for {name}.");
}
