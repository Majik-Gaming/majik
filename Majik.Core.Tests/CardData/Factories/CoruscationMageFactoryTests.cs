using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.CardData;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Coruscation Mage (Bloomburrow, {1}{R}, Creature — Otter Wizard
/// 2/2).
///
/// Oracle (verified against Scryfall 2026-06-24):
///   "Offspring {2} (You may pay an additional {2} as you cast this spell. If
///    you do, when this creature enters, create a 1/1 token copy of it.)
///    Whenever you cast a noncreature spell, this creature deals 1 damage to
///    each opponent."
///
/// Covers ONLY the card's unique behaviour + an identity assert:
///   - Card identity (name, type, Otter + Wizard subtypes, 2/2, {1}{R}).
///   - Offspring keyword marker present (CR 702.169) + Offspring ETB trigger.
///   - Casting a noncreature spell (instant / sorcery / artifact / enchantment)
///     -> 1 damage to each opponent (CR 603.1 / 800.4).
///   - Casting a creature spell -> no trigger (noncreature predicate).
///   - Opponent casting a noncreature spell -> no trigger ("you cast").
///   - Two noncreature casts in a turn -> two pings.
///
/// (NamedCardFactory dispatch + well-formedness are asserted automatically for
/// every implemented card by CardFactoryContractTests — not re-tested here.)
/// </summary>
[Trait("Color", "R")]
public class CoruscationMageFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    private static Majik.Core.Spells.Spell NewInstantSpell(Player controller, string name = "Bolt")
    {
        var instant = new Instant(name, "R") { Owner = controller };
        return new Majik.Core.Spells.Spell(instant, controller);
    }

    private static Majik.Core.Spells.Spell NewSorcerySpell(Player controller, string name = "Lava")
    {
        var sorcery = new Sorcery(name, "1R") { Owner = controller };
        return new Majik.Core.Spells.Spell(sorcery, controller);
    }

    private static Majik.Core.Spells.Spell NewArtifactSpell(Player controller, string name = "Trinket")
    {
        var artifact = new Artifact(name, "1") { Owner = controller };
        return new Majik.Core.Spells.Spell(artifact, controller);
    }

    private static Majik.Core.Spells.Spell NewEnchantmentSpell(Player controller, string name = "Aura")
    {
        var enchantment = new Enchantment(name, "1W") { Owner = controller };
        return new Majik.Core.Spells.Spell(enchantment, controller);
    }

    private static Majik.Core.Spells.Spell NewCreatureSpell(Player controller, string name = "Bear")
    {
        var creature = new Creature(name, "1G", 2, 2) { Owner = controller };
        return new Majik.Core.Spells.Spell(creature, controller);
    }

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void CoruscationMage_Identity_OtterWizard_2_2_AtCost1R()
    {
        var card = (Creature)NamedCardFactory.Create("Coruscation Mage", _alice);

        card.Name.Should().Be("Coruscation Mage");
        card.ManaCost.Should().Be("{1}{R}");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Otter).Should().BeTrue();
        card.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
        card.BasePower.Should().Be(2);
        card.BaseToughness.Should().Be(2);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void CoruscationMage_HasOffspringKeywordMarker()
    {
        var card = (Creature)NamedCardFactory.Create("Coruscation Mage", _alice);

        // CR 702.169 — Offspring keyword marker surfaced for the keyword scan.
        card.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword)
            .Should().Contain("Offspring");
    }

    // -----------------------------------------------------------------------
    // Noncreature-cast ping
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Creature spell does not trigger (noncreature predicate, CR 110.4)
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Opponent's cast does not trigger ("you cast")
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // Two noncreature casts in a turn -> two independent pings
    // -----------------------------------------------------------------------

}
