using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Harbinger's printed creature characteristics and named construction.</summary>
public class HarbingerOfTheSeasTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void HarbingerOfTheSeas_IsWizardCreature_AtCost1U_WithPT2_2()
    {
        var harbinger = (Creature)NamedCardFactory.Create("Harbinger of the Seas", _alice);

        harbinger.Name.Should().Be("Harbinger of the Seas");
        harbinger.HasType(CardType.Creature).Should().BeTrue();
        harbinger.ManaCost.Should().Be("{1}{U}{U}");
        harbinger.BasePower.Should().Be(2);
        harbinger.BaseToughness.Should().Be(2);
        harbinger.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
    }

    [Fact]
    public void NamedCardFactory_Dispatches_HarbingerOfTheSeas()
    {
        var harbinger = NamedCardFactory.Create("Harbinger of the Seas", _alice);

        harbinger.Should().BeOfType<Creature>();
        harbinger.Name.Should().Be("Harbinger of the Seas");
        harbinger.ManaCost.Should().Be("{1}{U}{U}");
    }

}
