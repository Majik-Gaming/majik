using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class UnearthInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheHandOffersCyclingForTwoAndTheDiscardPublishesOneCycle(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Unearth", ZoneType.Hand);
        var outside = game.Place(game.Alice, "Unearth", ZoneType.Graveyard);
        var top = game.Place(game.Alice, "Dark Ritual", ZoneType.Library);
        var cycles = game.Record<CardCycledEvent>();
        var discards = game.Record<DiscardedEvent>();
        var cycling = card.Abilities.OfType<ActivatedAbility>().Single();

        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, cycling)).Should().BeFalse("cycling costs {2} (CR 702.29a)");
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, outside.Abilities.OfType<ActivatedAbility>().Single())).Should().BeFalse(
            "cycling can only be activated from hand (CR 702.29a)");
        game.Alice.ManaPool.Total.Should().Be(2);
        cycles.Should().BeEmpty();
        discards.Should().BeEmpty();

        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
        cycles.Should().ContainSingle(e => e.Card == card && e.Player == game.Alice);
        discards.Should().ContainSingle(e => e.Card == card && e.WasCost && e.ForCycling);
        top.Zone.Should().Be(ZoneType.Library);

        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().Equal(top);
        cycles.Should().ContainSingle();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastingForBlackReturnsTheChosenCreatureWithoutCycling(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Unearth", ZoneType.Hand);
        var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var cycles = game.Record<CardCycledEvent>();

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, card, creature)).Should().BeTrue();
        await game.ResolveAsync();
        creature.Zone.Should().Be(ZoneType.Battlefield);
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        cycles.Should().BeEmpty();
    }
}
