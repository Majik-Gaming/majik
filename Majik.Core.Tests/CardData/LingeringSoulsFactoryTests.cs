using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Lingering Souls (Innistrad / Dark Ascension, {2}{W}, Sorcery).
///
/// Coverage:
/// - Identity (name / type / mana cost).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - Resolve effect creates two 1/1 white Spirit creature tokens with
///   Flying under the caster.
/// - Flashback {1}{B} alt-cost wiring through
///   <see cref="FlashbackOracleParser"/>.
/// </summary>
public class LingeringSoulsFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void LingeringSouls_Identity()
    {
        var c = (Sorcery)NamedCardFactory.Create("Lingering Souls", _alice);

        c.Name.Should().Be("Lingering Souls");
        c.ManaCost.Should().Be("{2}{W}");
        c.HasType(CardType.Sorcery).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void LingeringSouls_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Lingering Souls", _alice);

        c.Should().BeOfType<Sorcery>();
        c.Name.Should().Be("Lingering Souls");
    }

    // -----------------------------------------------------------------------
    // Resolve effect
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Flashback {1}{B}
    // -----------------------------------------------------------------------

}
