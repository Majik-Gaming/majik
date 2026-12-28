using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Banishing Light's build contracts.</summary>
[Trait("Color", "W")]
public class BanishingLightFactoryTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    public void Dispose() => _game.Dispose();

    [Fact]
    public void BanishingLight_Identity()
    {
        var c = (Enchantment)NamedCardFactory.Create("Banishing Light", _alice);

        c.Name.Should().Be("Banishing Light");
        c.ManaCost.Should().Be("{2}{W}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
        c.Abilities.OfType<TriggeredAbility>().Should().ContainSingle("the exile duration is created by the one entry ability");
    }
}
