using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// The printed card of Splinter Twin. What it grants is proved in real games by
/// <c>SplinterTwinInAGameTests</c>.
/// </summary>
public class SplinterTwinTests
{
    private readonly TestGame _game = new();

    [Fact]
    public void SplinterTwin_IsAura_AtCost2RR()
    {
        var st = SplinterTwinFactory.Create(_game.Alice);

        st.Name.Should().Be("Splinter Twin");
        st.HasType(CardType.Enchantment).Should().BeTrue();
        st.HasSubtype(CardSubtype.Aura).Should().BeTrue();
        st.IsAura.Should().BeTrue();
        st.ManaCost.Should().Be("{2}{R}{R}");
        st.Owner.Should().BeSameAs(_game.Alice);
        st.Controller.Should().BeSameAs(_game.Alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_SplinterTwin()
    {
        var st = NamedCardFactory.Create("Splinter Twin", _game.Alice);

        st.Should().BeOfType<Enchantment>();
        st.Name.Should().Be("Splinter Twin");
        st.ManaCost.Should().Be("{2}{R}{R}");
        st.HasSubtype(CardSubtype.Aura).Should().BeTrue();
    }
}
