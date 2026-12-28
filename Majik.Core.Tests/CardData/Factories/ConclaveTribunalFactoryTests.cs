using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Conclave Tribunal's build contracts.</summary>
[Trait("Color", "W")]
public class ConclaveTribunalFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void ConclaveTribunal_Identity()
    {
        var c = (Enchantment)NamedCardFactory.Create("Conclave Tribunal", _alice);

        c.Name.Should().Be("Conclave Tribunal");
        c.ManaCost.Should().Be("{3}{W}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);

        // Convoke and the targeted enters ability.
        c.Abilities.OfType<KeywordAbility>()
            .Should().ContainSingle(k => k.Keyword == "Convoke");
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.TargetRequests.Should().ContainSingle("the enters ability targets a permanent");
    }
}
