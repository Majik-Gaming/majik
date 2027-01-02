using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

[Trait("Color", "G")]
public sealed class VaultbornTyrantTests
{
    private const string Name = "Vaultborn Tyrant";

    [Fact]
    public void TheBuiltCardHasItsPrintedCharacteristics()
    {
        using var game = NewTable();
        var card = Assert.IsAssignableFrom<Creature>(game.Place(game.Alice, Name));

        Assert.Equal(Name, card.Name);
        Assert.Equal("{5}{G}{G}", card.ManaCost);
        Assert.Equal(7, card.GetEffectiveManaValue());
        Assert.Equal((6, 6), card.PrintedPowerToughness);
        Assert.True(card.HasSubtype(CardSubtype.Dinosaur));
        Assert.Contains(ManaColor.Green, card.GetEffectiveColors());
        Assert.True(card.HasEffectiveKeyword("Trample")); // CR 702.19.
        Assert.Same(game.Alice, card.Owner);
        Assert.Same(game.Alice, card.Controller);
    }

    [Fact]
    public async Task ItsOwnEntryGainsThreeAndDrawsOne()
    {
        using var game = NewTable();
        await game.EnterAsync(game.Alice, Name);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(23, game.Alice.LifeTotal);
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
        Assert.Equal(4, game.Alice.Zones.Library.Count);
    }

    [Theory]
    [InlineData("Durkwood Boars", true, true)]
    [InlineData("Hill Giant", true, false)]
    [InlineData("Durkwood Boars", false, false)]
    public async Task AnotherEntrantMustHavePowerFourAndTheSameController(string entrant, bool youControl, bool fires)
    {
        using var game = NewTable();
        game.Place(game.Alice, Name);
        await game.EnterAsync(youControl ? game.Alice : game.Bob, entrant);

        Assert.Equal(fires ? 1 : 0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(fires ? 23 : 20, game.Alice.LifeTotal);
        Assert.Equal(fires ? 1 : 0, game.Alice.Zones.Hand.Count);
    }

    [Fact]
    public async Task TheNontokenDeathMakesOneArtifactCopyThatCannotReplaceItself()
    {
        using var game = NewTable();
        var original = Assert.IsAssignableFrom<Creature>(game.Place(game.Alice, Name));
        original.Counters.Add(CounterType.PlusOnePlusOne);

        game.Leave(original, ZoneType.Graveyard);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        var copy = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), creature => creature.IsToken);
        Assert.Equal(Name, copy.Name);
        Assert.True(copy.HasType(CardType.Creature));
        Assert.True(copy.HasType(CardType.Artifact));
        Assert.True(copy.HasSubtype(CardSubtype.Dinosaur));
        Assert.Equal((6, 6), copy.PrintedPowerToughness);
        Assert.Equal(0, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, copy.Abilities.OfType<TriggeredAbility>().Count());
        Assert.Equal(23, game.Alice.LifeTotal);

        game.Leave(copy, ZoneType.Graveyard);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Empty(game.Alice.Zones.Battlefield.CardsView);
    }

    private static TestGame NewTable() => new(alice: new(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]));
}
