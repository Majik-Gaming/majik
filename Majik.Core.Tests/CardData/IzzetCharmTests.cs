using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Izzet Staticaster's flash and damage to creatures with the chosen name (CR 702.8).</summary>
public class IzzetCharmTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    [Fact]
    public void IzzetStaticaster_Create_HasCorrectShape()
    {
        var card = IzzetStaticasterFactory.Create(_alice);

        card.Name.Should().Be("Izzet Staticaster");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Human).Should().BeTrue();
        card.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
        card.ManaCostValue.TotalValue.Should().Be(3, because: "{1}{U}{R} = mana value 3");
        ((Creature)card).BasePower.Should().Be(0);
        ((Creature)card).BaseToughness.Should().Be(3);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void IzzetStaticaster_HasFlashKeyword()
    {
        var card = IzzetStaticasterFactory.Create(_alice);

        card.Abilities.OfType<KeywordAbility>()
            .Should().Contain(a => a.Keyword == "Flash",
            because: "CR 702.8 — Flash allows casting at instant speed");
    }

    [Fact]
    public void IzzetStaticaster_NamedCardFactory_Dispatch()
    {
        var dispatched = NamedCardFactory.Create("Izzet Staticaster", _alice);

        dispatched.Should().BeOfType<Creature>();
        dispatched.Name.Should().Be("Izzet Staticaster");
    }

    // -----------------------------------------------------------------------
    // Izzet Staticaster — activated ability
    // -----------------------------------------------------------------------

    [Fact]
    public void IzzetStaticaster_ActivatedAbility_Deals1DamageToTargetAndSameNamedCreatures()
    {
        // Bob controls three 1/1 goblins with the same name, plus one bear.
        var goblin1 = new Creature("Goblin Guide", "{R}", 2, 2) { Owner = _bob, Controller = _bob };
        goblin1.SetZone(ZoneType.Battlefield);
        var goblin2 = new Creature("Goblin Guide", "{R}", 2, 2) { Owner = _bob, Controller = _bob };
        goblin2.SetZone(ZoneType.Battlefield);
        var goblin3 = new Creature("Goblin Guide", "{R}", 2, 2) { Owner = _bob, Controller = _bob };
        goblin3.SetZone(ZoneType.Battlefield);
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2) { Owner = _bob, Controller = _bob };
        bear.SetZone(ZoneType.Battlefield);

        // Alice's allCreaturesResolver returns all four creatures.
        var allCreatures = new List<Creature> { goblin1, goblin2, goblin3, bear };

        var staticaster = IzzetStaticasterFactory.Create(
            _alice,
            allCreaturesResolver: () => allCreatures);
        staticaster.SetZone(ZoneType.Battlefield);

        // Get the activated ability and supply the target (goblin1).
        var ability = staticaster.Abilities.OfType<ActivatedAbility>().Single();
        ability.SetChosenTargets(new IReadOnlyList<object>[]
        {
            new object[] { goblin1 },
        });

        ability.Resolve();

        // goblin1 is the primary target — takes 1 damage.
        goblin1.Damage.Should().Be(1,
            because: "the primary target takes 1 damage from Izzet Staticaster");

        // goblin2 and goblin3 share the name "Goblin Guide" — each takes 1 damage.
        goblin2.Damage.Should().Be(1,
            because: "goblin2 has the same name as the target — swept for 1 damage");
        goblin3.Damage.Should().Be(1,
            because: "goblin3 has the same name as the target — swept for 1 damage");

        // The bear has a different name — no damage.
        bear.Damage.Should().Be(0,
            because: "'Grizzly Bears' does not match 'Goblin Guide'");
    }

    [Fact]
    public void IzzetStaticaster_SingleArgCreate_OnlyDamagesPrimaryTarget()
    {
        // Without allCreaturesResolver the name-sweep is a no-op; only
        // the primary target takes 1 damage.
        var goblin1 = new Creature("Goblin Guide", "{R}", 2, 2) { Owner = _bob, Controller = _bob };
        goblin1.SetZone(ZoneType.Battlefield);
        var goblin2 = new Creature("Goblin Guide", "{R}", 2, 2) { Owner = _bob, Controller = _bob };
        goblin2.SetZone(ZoneType.Battlefield);

        var staticaster = IzzetStaticasterFactory.Create(_alice);
        staticaster.SetZone(ZoneType.Battlefield);

        var ability = staticaster.Abilities.OfType<ActivatedAbility>().Single();
        ability.SetChosenTargets(new IReadOnlyList<object>[]
        {
            new object[] { goblin1 },
        });

        ability.Resolve();

        goblin1.Damage.Should().Be(1, because: "primary target always takes 1 damage");
        goblin2.Damage.Should().Be(0,
            because: "without allCreaturesResolver the name-sweep does not fire");
    }
}
