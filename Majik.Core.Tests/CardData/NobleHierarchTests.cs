using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="NobleHierarchFactory"/>.
///
/// Covers:
/// - Identity (name, mana cost, Human + Druid subtypes, 0/1,
///   owner/controller).
/// - NamedCardFactory dispatch.
/// - Three mana abilities ({G}, {W}, {U}) present and produce correct mana.
/// - Exalted keyword marker attached (CR 702.83).
/// </summary>
public class NobleHierarchTests
{
    private readonly Player _alice = new("Alice", 20);

    // ── Identity ─────────────────────────────────────────────────────────

    [Fact]
    public void NobleHierarch_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Noble Hierarch", _alice);

        c.Name.Should().Be("Noble Hierarch");
        c.ManaCost.Should().Be("{G}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Human).Should().BeTrue();
        c.HasSubtype(CardSubtype.Druid).Should().BeTrue();
        c.BasePower.Should().Be(0);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NobleHierarch_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Noble Hierarch", _alice);

        c.Should().BeOfType<Creature>();
        c.Name.Should().Be("Noble Hierarch");
        ((Creature)c).HasSubtype(CardSubtype.Human).Should().BeTrue();
        ((Creature)c).HasSubtype(CardSubtype.Druid).Should().BeTrue();
    }

    // ── Mana abilities ────────────────────────────────────────────────────

    [Fact]
    public void NobleHierarch_HasThreeManaAbilities()
    {
        var c = (Creature)NamedCardFactory.Create("Noble Hierarch", _alice);

        var manaAbilities = c.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(3,
            "Noble Hierarch has {T}: Add {G}, {T}: Add {W}, and {T}: Add {U}.");
    }

    [Fact]
    public void NobleHierarch_GreenManaAbility_ProducesGreenMana()
    {
        var c = (Creature)NamedCardFactory.Create("Noble Hierarch", _alice);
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
        c.IsTapped.Should().BeTrue("activating the {T} mana ability taps Noble Hierarch.");
    }

    [Fact]
    public void NobleHierarch_ManaAbilitiesCoversWhiteAndBlue()
    {
        var c = (Creature)NamedCardFactory.Create("Noble Hierarch", _alice);

        // ManaCost.ToString() returns bare letters: "G", "W", "U" — no braces.
        var manaStrings = c.Abilities.OfType<ManaAbility>()
            .Select(a => a.ManaGenerated?.ToString())
            .OrderBy(s => s)
            .ToList();

        manaStrings.Should().BeEquivalentTo(new[] { "G", "U", "W" },
            "Noble Hierarch taps for G, W, or U (ManaCost.ToString omits braces).");
    }

    // ── Exalted keyword marker ────────────────────────────────────────────

    [Fact]
    public void NobleHierarch_HasExaltedKeywordMarker()
    {
        var c = (Creature)NamedCardFactory.Create("Noble Hierarch", _alice);

        var exalted = c.Abilities.OfType<KeywordAbility>()
            .FirstOrDefault(k => k.Keyword == "Exalted");

        exalted.Should().NotBeNull("Exalted keyword marker must be present (CR 702.83).");
    }
}
