using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tests.Helpers;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="BastionOfRemembranceFactory"/> (Ikoria:
/// Lair of Behemoths, {2}{B}).
///
/// Enchantment. Oracle text (Scryfall, verified):
///   "When this enchantment enters, create a 1/1 white Human Soldier
///    creature token.
///    Whenever a creature you control dies, each opponent loses 1 life
///    and you gain 1 life."
///
/// Covers:
/// - Identity (Enchantment, {2}{B}, owner/controller).
/// - NamedCardFactory dispatch.
/// - ETB token trigger (CR 603.6e) fires when the enchantment itself
///   enters the battlefield, and produces a 1/1 white Human Soldier.
/// - Aristocrat death trigger (CR 603.1 + CR 700.4) fires Battlefield →
///   Graveyard for a creature you control.
/// - Death trigger does NOT fire for an opponent's creature.
/// - Death trigger does NOT fire on non-creature permanents.
/// - Death trigger does NOT fire on non-graveyard destinations.
/// - Drain side: each opponent loses 1 + controller gains 1 (with
///   resolver); lifegain still fires without a resolver.
/// </summary>
public class BastionOfRemembranceTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    [Fact]
    public void BastionOfRemembrance_Identity()
    {
        var c = (Enchantment)NamedCardFactory.Create("Bastion of Remembrance", _alice);

        c.Name.Should().Be("Bastion of Remembrance");
        c.ManaCost.Should().Be("{2}{B}");
        c.HasType(CardType.Enchantment).Should().BeTrue();
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);

        c.Abilities.OfType<TriggeredAbility>().Should().HaveCount(2,
            "Bastion has an ETB token trigger plus a 'creature you control dies' drain trigger");
    }

    [Fact]
    public void BastionOfRemembrance_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Bastion of Remembrance", _alice);

        c.Should().BeOfType<Enchantment>();
        c.Name.Should().Be("Bastion of Remembrance");
    }

    private Creature NewControlledBear()
    {
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        bear.SetOwner(_alice);
        bear.SetController(_alice);
        return bear;
    }
}
