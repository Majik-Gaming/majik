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

/// <summary>Curiosity as printed; its trigger is played in Majik.Core.Api.Tests.</summary>
[Trait("Color", "U")]
public class CuriosityCardTests
{
    private readonly Player _alice = new TestGame().Alice;

    [Fact]
    public void Curiosity_Identity()
    {
        var c = (Enchantment)NamedCardFactory.Create("Curiosity", _alice);

        c.Name.Should().Be("Curiosity");
        c.ManaCost.Should().Be("{U}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.HasSubtype(CardSubtype.Aura).Should().BeTrue();
    }
}
