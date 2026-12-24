using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="ToxicDelugeFactory"/>.
///
/// Card: Toxic Deluge — Sorcery {2}{B} (Commander 2013).
///   "As an additional cost to cast this spell, pay X life.
///    All creatures get -X/-X until end of turn."
///
/// Identity and dispatch only: the life paid and the sweep are proved in real games
/// (PayXLifeInAGameTests, BoardWipesInAGameTests).
/// </summary>
public class ToxicDelugeTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void ToxicDeluge_Identity()
    {
        var c = ToxicDelugeFactory.Create(_alice);

        c.Name.Should().Be("Toxic Deluge");
        c.ManaCost.Should().Be("{2}{B}");
        c.HasType(CardType.Sorcery).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_ToxicDeluge()
    {
        var card = NamedCardFactory.Create("Toxic Deluge", _alice);

        card.Should().BeOfType<Sorcery>();
        card.Name.Should().Be("Toxic Deluge");
        card.HasType(CardType.Sorcery).Should().BeTrue();
        card.ManaCost.Should().Be("{2}{B}");
        card.Owner.Should().BeSameAs(_alice);
    }
}
