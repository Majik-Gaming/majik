using Majik.Core.CardData;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Borrowed Time's build contracts.</summary>
[Trait("Color", "W")]
public class BorrowedTimeFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void BorrowedTime_Identity()
    {
        var c = (Enchantment)NamedCardFactory.Create("Borrowed Time", _alice);

        c.Name.Should().Be("Borrowed Time");
        c.ManaCost.Should().Be("{2}{W}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.TargetRequests.Should().ContainSingle("the enters ability targets a permanent");
    }
}
