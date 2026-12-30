using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Orcish Bowmasters as printed; its trigger is played in Majik.Core.Api.Tests.</summary>
public class OrcishBowmastersTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void OrcishBowmasters_NameIsCorrect()
    {
        var ob = (Creature)NamedCardFactory.Create("Orcish Bowmasters", _alice);

        ob.Name.Should().Be("Orcish Bowmasters");
    }

    [Fact]
    public void OrcishBowmasters_IsCreature()
    {
        var ob = (Creature)NamedCardFactory.Create("Orcish Bowmasters", _alice);

        ob.HasType(CardType.Creature).Should().BeTrue();
    }

    [Fact]
    public void OrcishBowmasters_HasCorrectSubtypes()
    {
        var ob = (Creature)NamedCardFactory.Create("Orcish Bowmasters", _alice);

        ob.HasSubtype(CardSubtype.Orc).Should().BeTrue("Orcish Bowmasters is an Orc");
        ob.HasSubtype(CardSubtype.Archer).Should().BeTrue("Orcish Bowmasters is an Archer");
    }

    [Fact]
    public void OrcishBowmasters_HasCorrectStats()
    {
        var ob = (Creature)NamedCardFactory.Create("Orcish Bowmasters", _alice);

        ob.BasePower.Should().Be(1);
        ob.BaseToughness.Should().Be(1);
    }

    [Fact]
    public void OrcishBowmasters_OwnerAndControllerAreSet()
    {
        var ob = (Creature)NamedCardFactory.Create("Orcish Bowmasters", _alice);

        ob.Owner.Should().BeSameAs(_alice);
        ob.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // Flash keyword
    // -----------------------------------------------------------------------

    [Fact]
    public void OrcishBowmasters_HasFlashKeyword()
    {
        var ob = (Creature)NamedCardFactory.Create("Orcish Bowmasters", _alice);

        ob.Abilities.OfType<KeywordAbility>()
            .Should().ContainSingle(a => a.Keyword == "Flash",
                "Orcish Bowmasters has Flash");
    }

    // -----------------------------------------------------------------------
    // Triggered + activated ability shape (v2)
    // -----------------------------------------------------------------------

    [Fact]
    public void OrcishBowmasters_HasNoActivatedAbilities()
    {
        var ob = (Creature)NamedCardFactory.Create("Orcish Bowmasters", _alice);

        ob.Abilities.OfType<ActivatedAbility>().Should().BeEmpty(
            "Orcish Bowmasters has no activated abilities");
    }
}
