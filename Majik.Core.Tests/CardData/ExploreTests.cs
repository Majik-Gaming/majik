using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class ExploreTests
{
    [Fact]
    public void ExploreDispatchesToTheGeneratedSorcery()
    {
        using var game = new TestGame();
        var card = game.Game.CreateCard(game.Alice, "Explore");
        card.Should().BeOfType<Sorcery>();
        card.Name.Should().Be("Explore");
        card.ManaCost.Should().Be("{1}{G}");
        card.HasType(CardType.Sorcery).Should().BeTrue();
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
        var definition = NamedCardFactory.DefinitionOf("Explore");
        definition.Should().NotBeNull();
        ((Card)card).Definition.Should().BeSameAs(definition);
        definition!.Faces[0].Spell!.Effect.Should().BeOfType<EffectDef.Sequence>().Which.Steps.Should().Equal(
            new EffectDef.AdditionalLandPlayThisTurn(), new EffectDef.Draw(new QuantityDef.Fixed(1)));
    }

    [Fact]
    public async Task ExploreWithAnEmptyLibraryStillGrantsAPermissionAndTheDrawLosesTheGame()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Explore", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();

        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
        game.Bob.HasLost.Should().BeFalse();
        game.Services.LandDrops.MaxLandDropsThisTurn(game.Alice).Should().Be(2);
    }
}
