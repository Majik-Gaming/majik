using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class ChokeTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Choke_IsEnchantment_At2G()
    {
        using var game = new TestGame();
        var c = game.Place(game.Alice, "Choke");

        c.Name.Should().Be("Choke");
        c.ManaCost.Should().Be("{2}{G}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Owner.Should().BeSameAs(game.Alice);
        c.Controller.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_Choke()
    {
        var card = NamedCardFactory.Create("Choke", _alice);

        card.Should().BeOfType<Enchantment>();
        card.Name.Should().Be("Choke");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.ManaCost.Should().Be("{2}{G}");
        card.Owner.Should().BeSameAs(_alice);
    }
}
