using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Wilderness Reclamation (Ravnica Allegiance, {3}{G}): identity and the shape a game builds. Its end step is played in
/// <c>WildernessReclamationCardInAGameTests</c>.
/// </summary>
public class WildernessReclamationTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void WildernessReclamation_Identity()
    {
        var c = NamedCardFactory.Create("Wilderness Reclamation", _alice);

        c.Name.Should().Be("Wilderness Reclamation");
        c.ManaCost.Should().Be("{3}{G}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void WildernessReclamation_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Wilderness Reclamation", _alice);

        c.Should().BeOfType<Enchantment>("Wilderness Reclamation is an Enchantment");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "end-step trigger is attached");
    }
}
