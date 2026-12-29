using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Glorybringer as printed; its exert line is played in Majik.Core.Api.Tests.</summary>
[Trait("Color", "R")]
public class GlorybringerCardTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    // -------------------------------------------------------------------------
    // Identity
    // -------------------------------------------------------------------------

    [Fact]
    public void Create_ShipsDragonShape()
    {
        var dragon = (Creature)NamedCardFactory.Create("Glorybringer", _alice);

        dragon.Should().BeOfType<Creature>();
        dragon.Name.Should().Be("Glorybringer");
        dragon.Power.Should().Be(4);
        dragon.Toughness.Should().Be(4);
        dragon.ManaCost.Should().Be("{3}{R}{R}");
        dragon.ManaCostValue.TotalValue.Should().Be(5);
        dragon.HasSubtype(CardSubtype.Dragon).Should().BeTrue();
        dragon.Owner.Should().BeSameAs(_alice);
        dragon.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Create_AttachesFlying_Haste()
    {
        var dragon = (Creature)NamedCardFactory.Create("Glorybringer", _alice);

        var keywords = dragon.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword)
            .ToList();
        keywords.Should().Contain("Flying");
        keywords.Should().Contain("Haste");
    }
}
