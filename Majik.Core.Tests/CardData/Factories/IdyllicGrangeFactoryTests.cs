using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Idyllic Grange's printed characteristics and intrinsic white mana (CR 305.6).</summary>
[Trait("Color", "W")]
public class IdyllicGrangeFactoryTests
{
    [Fact]
    public void Create_Identity_LandPlainsNonbasicNonlegendary()
    {
        using var game = new TestGame();
        var grange = NamedCardFactory.Create("Idyllic Grange", game.Alice);

        grange.Name.Should().Be("Idyllic Grange");
        grange.HasType(CardType.Land).Should().BeTrue();
        grange.HasSubtype(CardSubtype.Plains).Should().BeTrue();
        grange.HasSupertype(CardSupertype.Basic).Should().BeFalse();
        grange.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        grange.Owner.Should().BeSameAs(game.Alice);
        grange.Controller.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public void Create_HasManaAbility_ProducesWhite()
    {
        using var game = new TestGame();
        var grange = (Land)game.Place(game.Alice, "Idyllic Grange");
        var mana = grange.Abilities.OfType<IManaAbility>().Should().ContainSingle().Which;
        mana.CanActivate().Should().BeTrue();

        var produced = mana.Activate();
        produced.White.Should().Be(1);
        produced.Generic.Should().Be(0);
        grange.IsTapped.Should().BeTrue();
    }
}
