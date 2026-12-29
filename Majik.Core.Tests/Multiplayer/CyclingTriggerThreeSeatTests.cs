using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CyclingTriggerThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Howler's Heavy", 2, OpponentWordings.AnOpponent, false)]
    [ThreeSeatCase("Howler's Heavy", 2, OpponentWordings.AnOpponent, true)]
    public async Task CyclingWeakensAChosenOpponentsCreatureOrVehicleUntilEndOfTurn(string name, bool targetVehicle)
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new(Deck: ["Island"]));
        game.SetTurn(game.Carol);
        var creatures = game.Players.ToDictionary(seat => seat, seat => (Permanent)game.Place(seat, "Grizzly Bears"));
        var vehicles = game.Players.ToDictionary(seat => seat, seat => (Permanent)game.Place(seat, "Sky Skiff"));
        var vehicle = vehicles[game.Carol];
        var target = targetVehicle ? vehicle : creatures[game.Carol];
        vehicle.IsEffectivelyCreature().Should().BeFalse();

        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var cycling = card.Abilities.OfType<ActivatedAbility>()
            .Single(ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling));
        // CR 702.29c: paying the cycling cost triggers the separate targeted ability.
        game.Script(game.Alice).QueueTargets([target]);
        game.AddMana(game.Alice, "1U");
        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle(draw => draw.Name == "Island");
        Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates.Should().BeEquivalentTo(
            new object[] { creatures[game.Bob], creatures[game.Carol], vehicles[game.Bob], vehicle });

        // CR 301.7a–b: the modifier applies when the uncrewed target later becomes a creature.
        if (targetVehicle)
        {
            vehicle.IsEffectivelyCreature().Should().BeFalse();
            await CrewAsync();
        }

        var toughness = targetVehicle ? 3 : 2;
        (target.GetEffectivePower(), target.GetEffectiveToughness()).Should().Be((-1, toughness));
        creatures[game.Alice].GetEffectivePower().Should().Be(2);
        creatures[game.Bob].GetEffectivePower().Should().Be(2);

        // CR 514.2: cleanup ends both the power modifier and the crew effect.
        await game.RunTurnAsync(game.Carol, turn: 1);
        if (targetVehicle)
        {
            vehicle.IsEffectivelyCreature().Should().BeFalse();
            game.SetTurn(game.Alice, turn: 2);
            await CrewAsync();
        }
        (target.GetEffectivePower(), target.GetEffectiveToughness()).Should().Be((2, toughness));

        async Task CrewAsync()
        {
            var crew = Assert.Single(vehicle.Abilities.OfType<IActivatedAbility>());
            (await game.ActivateAsync(game.Carol, crew)).Should().BeTrue();
            await game.ResolveAsync();
            vehicle.IsEffectivelyCreature().Should().BeTrue();
        }
    }
}
