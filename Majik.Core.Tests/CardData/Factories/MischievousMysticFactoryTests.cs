using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Factory shape. Draw behavior is exercised by DrawTriggersInAGameTests.</summary>
public class MischievousMysticFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Identity_HumanWizard_2_1_AtCost1U_WithFlying()
    {
        var m = MischievousMysticFactory.Create(_alice);

        m.Name.Should().Be("Mischievous Mystic");
        m.ManaCost.Should().Be("{1}{U}");
        m.HasType(CardType.Creature).Should().BeTrue();
        m.HasSubtype(CardSubtype.Human).Should().BeTrue();
        m.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
        m.BasePower.Should().Be(2);
        m.BaseToughness.Should().Be(1);
        CombatAbilities.HasFlying(m).Should().BeTrue();
        m.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1);
    }
}
