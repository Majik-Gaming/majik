using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="IgnobleHierarchFactory"/>.
///
/// Covers:
/// - Identity (name, mana cost, Goblin + Shaman subtypes, 0/1,
///   owner/controller).
/// - NamedCardFactory dispatch.
/// - Three mana abilities ({B}, {R}, {G}) present and produce correct mana.
/// - Exalted keyword marker attached (CR 702.83).
/// </summary>
[Trait("Color", "G")]
public class IgnobleHierarchFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // ── Identity ─────────────────────────────────────────────────────────

    [Fact]
    public void IgnobleHierarch_Identity()
    {
        var c = IgnobleHierarchFactory.Create(_alice);

        c.Name.Should().Be("Ignoble Hierarch");
        c.ManaCost.Should().Be("{G}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Goblin).Should().BeTrue();
        c.HasSubtype(CardSubtype.Shaman).Should().BeTrue();
        c.BasePower.Should().Be(0);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // ── Mana abilities ────────────────────────────────────────────────────

    [Fact]
    public void IgnobleHierarch_HasThreeManaAbilities()
    {
        var c = IgnobleHierarchFactory.Create(_alice);

        var manaAbilities = c.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(3,
            "Ignoble Hierarch has {T}: Add {B}, {T}: Add {R}, and {T}: Add {G}.");
    }

    [Fact]
    public void IgnobleHierarch_GreenManaAbility_ProducesGreenMana()
    {
        var c = IgnobleHierarchFactory.Create(_alice);
        c.SetZone(ZoneType.Battlefield);
        // CR 302.6 — clear summoning sickness so this test exercises mana
        // production rather than the {T} sickness gate.
        c.ClearSummoningSickness();

        // ManaCost.ToString() returns "G" (no braces) — see ManaCost.cs line 242.
        var greenAbility = c.Abilities.OfType<ManaAbility>()
            .FirstOrDefault(a => a.ManaGenerated?.ToString() == "G");

        greenAbility.Should().NotBeNull("{T}: Add {G} must be present.");
        greenAbility!.CanActivate().Should().BeTrue("creature is untapped.");

        var mana = greenAbility.Activate();
        mana.ToString().Should().Be("G",
            "activating the {G} ability produces one green mana (ManaCost.ToString omits braces).");
        c.IsTapped.Should().BeTrue("activating the {T} mana ability taps Ignoble Hierarch.");
    }

    [Fact]
    public void IgnobleHierarch_ManaAbilitiesCoverBlackAndRed()
    {
        var c = IgnobleHierarchFactory.Create(_alice);

        // ManaCost.ToString() returns bare letters: "B", "R", "G" — no braces.
        var manaStrings = c.Abilities.OfType<ManaAbility>()
            .Select(a => a.ManaGenerated?.ToString())
            .OrderBy(s => s)
            .ToList();

        manaStrings.Should().BeEquivalentTo(new[] { "B", "G", "R" },
            "Ignoble Hierarch taps for B, R, or G (ManaCost.ToString omits braces).");
    }

    // ── Exalted keyword marker ────────────────────────────────────────────

    [Fact]
    public void IgnobleHierarch_HasExaltedKeywordMarker()
    {
        var c = IgnobleHierarchFactory.Create(_alice);

        var exalted = c.Abilities.OfType<KeywordAbility>()
            .FirstOrDefault(k => k.Keyword == "Exalted");

        exalted.Should().NotBeNull("Exalted keyword marker must be present (CR 702.83).");
    }
}
