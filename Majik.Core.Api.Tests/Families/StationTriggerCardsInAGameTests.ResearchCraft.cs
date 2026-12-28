using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StationTriggerCardsInAGameTests
{
    private const string ResearchCraft = "Uthros Research Craft";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(ResearchCraft, 2)]
    [Validates(ResearchCraft, 4)]
    public async Task ResearchCraftDrawsThenChargesAndCountsItsArtifacts(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var ship = (Permanent)game.Place(you, ResearchCraft);
        var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>());
        var first = game.Place(you, "Mox Sapphire", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, first));
        await game.ResolveAsync();
        Assert.Equal(0, ship.Counters.Count(CounterType.Charge));
        Assert.Equal(0, you.Zones.Hand.Count);

        var crew = (Permanent)game.Place(you, "Hill Giant");
        game.Script(you).QueueChoice(_ => [crew]);
        Assert.True(await game.ActivateAsync(you, station));
        await game.ResolveAsync();
        Assert.True(crew.IsTapped);
        Assert.Equal(3, ship.Counters.Count(CounterType.Charge));
        Assert.False(ship.IsEffectivelyCreature());

        var countersAtDraw = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Player == you) countersAtDraw.Add(ship.Counters.Count(CounterType.Charge));
        });
        var second = game.Place(you, "Sol Ring", ZoneType.Hand);
        game.AddMana(you, "{1}");
        Assert.True(await game.CastAsync(you, second));
        await game.ResolveAsync();
        Assert.Equal([3], countersAtDraw);
        Assert.Equal(4, ship.Counters.Count(CounterType.Charge));
        Assert.Equal(1, you.Zones.Hand.Count);

        var pilot = (Permanent)game.Place(you, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Pilot", "", 8, 8).Build(), you));
        game.Script(you).QueueChoice(_ => [pilot]);
        Assert.True(await game.ActivateAsync(you, station));
        await game.ResolveAsync();
        Assert.Equal(12, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.IsEffectivelyCreature());
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((3, 8), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        game.Leave(first, ZoneType.Graveyard);
        Assert.Equal(2, ship.GetEffectivePower());
    }
}
