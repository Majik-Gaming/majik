using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Golgari Grave-Troll (Ravnica: City of Guilds, {3}{B}{G}).
///
/// Covers:
///   - Card identity (name, mana cost, base 0/0, Zombie Troll subtypes).
///   - NamedCardFactory dispatch.
///   - Dredge 6 keyword marker (CR 702.52) with Arg = 6.
/// </summary>
public class GolgariGraveTrollTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void GraveTroll_Is_ZombieTroll_0_0_At_3BG()
    {
        var troll = GolgariGraveTrollFactory.Create(_alice);

        troll.Name.Should().Be("Golgari Grave-Troll");
        troll.ManaCost.Should().Be("{3}{B}{G}");
        troll.BasePower.Should().Be(0);
        troll.BaseToughness.Should().Be(0);
        troll.HasType(CardType.Creature).Should().BeTrue();
        troll.HasSubtype(CardSubtype.Zombie).Should().BeTrue();
        troll.HasSubtype(CardSubtype.Troll).Should().BeTrue();
        troll.Owner.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_GraveTroll()
    {
        var card = NamedCardFactory.Create("Golgari Grave-Troll", _alice);

        card.Should().BeOfType<Creature>();
        card.HasSubtype(CardSubtype.Zombie).Should().BeTrue();
        card.HasSubtype(CardSubtype.Troll).Should().BeTrue();
    }

    [Fact]
    public void GraveTroll_HasDredge6Marker()
    {
        var troll = GolgariGraveTrollFactory.Create(_alice);

        troll.Abilities.OfType<KeywordAbility>()
            .Should().ContainSingle(k => k.Keyword == "Dredge")
            .Which.Arg.Should().Be(6);
    }

}
