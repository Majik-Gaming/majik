using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Shape tests for <see cref="ContainmentConstructFactory"/>. What its discard trigger does is proved in real
/// games (<c>PerCardDiscardTriggersInAGameTests</c>).
/// </summary>
public class ContainmentConstructTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void ContainmentConstruct_Identity()
    {
        var c = (Creature)_game.Game.CreateCard(_alice, "Containment Construct");

        c.Name.Should().Be("Containment Construct");
        c.ManaCost.Should().Be("{2}");
        c.HasType(CardType.Creature).Should().BeTrue("Containment Construct is a creature");
        c.HasType(CardType.Artifact).Should().BeTrue("Containment Construct is also an artifact");
        c.HasSubtype(CardSubtype.Construct).Should().BeTrue();
        c.Power.Should().Be(2);
        c.Toughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);

        c.Abilities.OfType<TriggeredAbility>()
            .Should().HaveCount(1, "the discard trigger is attached");
    }

    [Fact]
    public void ContainmentConstruct_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Containment Construct", _alice);

        c.Should().BeOfType<Creature>();
        c.Name.Should().Be("Containment Construct");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasSubtype(CardSubtype.Construct).Should().BeTrue();
    }

    [Fact]
    public void ContainmentConstruct_Trigger_GatedToBattlefield()
    {
        var c = (Creature)_game.Game.CreateCard(_alice, "Containment Construct");
        var trigger = c.Abilities.OfType<TriggeredAbility>().Single();

        trigger.ActiveZones.Should().Contain(ZoneType.Battlefield,
            "CR 113.6 — abilities on permanent cards function only from the battlefield");
        trigger.ActiveZones.Should().NotContain(ZoneType.Hand);
        trigger.ActiveZones.Should().NotContain(ZoneType.Graveyard);
    }
}
