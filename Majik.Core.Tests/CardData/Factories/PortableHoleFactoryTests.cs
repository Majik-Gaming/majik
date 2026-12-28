using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Portable Hole's build contracts.</summary>
[Trait("Color", "W")]
public class PortableHoleFactoryTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    public void Dispose() => _game.Dispose();

    [Fact]
    public void PortableHole_Identity()
    {
        var c = (Artifact)NamedCardFactory.Create("Portable Hole", _alice);

        c.Name.Should().Be("Portable Hole");
        c.ManaCost.Should().Be("{W}");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle("the exile duration is created by the one entry ability");
    }
}
