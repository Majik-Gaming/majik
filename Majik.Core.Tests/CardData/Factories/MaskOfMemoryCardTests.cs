using System.Linq;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Mask of Memory as printed; its trigger is played in Majik.Core.Api.Tests.</summary>
[Trait("Color", "C")]
public class MaskOfMemoryCardTests
{
    private readonly Player _alice = new TestGame().Alice;

    [Fact]
    public void MaskOfMemory_Identity()
    {
        var c = (Artifact)NamedCardFactory.Create("Mask of Memory", _alice);

        c.Name.Should().Be("Mask of Memory");
        c.ManaCost.Should().Be("{2}");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasSubtype(CardSubtype.Equipment).Should().BeTrue(
            "Mask of Memory is an Equipment");
    }

    [Fact]
    public void MaskOfMemory_HasEquipOne()
    {
        var c = (Artifact)NamedCardFactory.Create("Mask of Memory", _alice);

        var equip = c.Abilities.OfType<EquipActivatedAbility>().Single();
        equip.EquipCost.Generic.Should().Be(1, "Equip {1} is the printed cost");
    }

    // -----------------------------------------------------------------------
    // Combat-damage-to-a-player trigger gating (CR 510 / 603.1)
    // -----------------------------------------------------------------------
}
