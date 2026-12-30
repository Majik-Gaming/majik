using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// The printed card of Tezzeret's Touch. Its animation is proved in real games by <c>AttachedAnimationInAGameTests</c>.
/// </summary>
public class TezzeretsTouchTests
{
    private readonly TestGame _game = new();

    [Fact]
    public void Tezzeret_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Tezzeret's Touch", _game.Alice);

        c.Should().BeOfType<Enchantment>();
        c.Name.Should().Be("Tezzeret's Touch");
        c.HasSubtype(CardSubtype.Aura).Should().BeTrue();
        c.ManaCost.Should().Be("{1}{U}{B}");
        c.Owner.Should().BeSameAs(_game.Alice);
        c.Controller.Should().BeSameAs(_game.Alice);
    }
}
