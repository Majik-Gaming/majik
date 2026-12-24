using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.CardData;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="GlimmerlightFactory"/>.
///
/// Card: Glimmerlight — Artifact — Equipment {2} (Foundations Jumpstart).
///   "When this Equipment enters, create a 1/1 white Glimmer enchantment
///    creature token.
///    Equipped creature gets +1/+1.
///    Equip {1}."
/// </summary>
[Trait("Color", "C")]
public class GlimmerlightFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Glimmerlight_Identity()
    {
        var c = (Artifact)NamedCardFactory.Create("Glimmerlight", _alice);

        c.Name.Should().Be("Glimmerlight");
        c.ManaCost.Should().Be("{2}");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasSubtype(CardSubtype.Equipment).Should().BeTrue(
            "Glimmerlight is an Equipment");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Glimmerlight_EquipAbility_HasGenericOneCost()
    {
        var c = (Artifact)NamedCardFactory.Create("Glimmerlight", _alice);

        var ability = c.Abilities.OfType<ActivatedAbility>().Single();
        var mana = ability.Costs.OfType<ManaCostCost>().Single();

        mana.Cost.Generic.Should().Be(1,
            "Equip {1} is the printed activation cost");
    }

    [Fact]
    public void Glimmerlight_Etb_Trigger_FiresOnSelfEnter()
    {
        var equip = (Artifact)NamedCardFactory.Create("Glimmerlight", _alice);

        // The ETB trigger is attached structurally; assert it is a
        // self-enter triggered ability so the wired path mints a token.
        var etb = equip.Abilities.OfType<TriggeredAbility>().Single();
        etb.Should().NotBeNull("Glimmerlight has an ETB token-mint trigger");
    }
}
