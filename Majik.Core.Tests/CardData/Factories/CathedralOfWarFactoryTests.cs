using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="CathedralOfWarFactory"/> (Gatecrash).
///
/// Oracle text:
///   "This land enters tapped.
///    Exalted (Whenever a creature you control attacks alone, that creature
///    gets +1/+1 until end of turn.)
///    {T}: Add {C}."
///
/// Covers the card's UNIQUE behaviour:
/// - Identity (name, Land type, {T}: Add {C} mana ability).
/// - Enters-tapped (CR 614.1c) via the registered EntersTappedReplacement.
/// - Exalted keyword marker (CR 702.83).
/// </summary>
[Trait("Color", "C")]
public class CathedralOfWarFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // ── Identity ─────────────────────────────────────────────────────────

    [Fact]
    public void CathedralOfWar_Identity()
    {
        var land = CathedralOfWarFactory.Create(_alice);

        land.Name.Should().Be("Cathedral of War");
        land.HasType(CardType.Land).Should().BeTrue();
        land.Owner.Should().BeSameAs(_alice);
        land.Controller.Should().BeSameAs(_alice);

        // {T}: Add {C} — the single colourless mana ability.
        var manaAbilities = land.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(1,
            "Cathedral of War has exactly one mana ability: {T}: Add {C}.");
        // ManaCost.ToString() omits braces — "{C}" -> "C".
        manaAbilities[0].ManaGenerated?.ToString().Should().Be("C",
            "Cathedral of War taps for one colourless mana.");
    }

    // ── Enters tapped (CR 614.1c) ────────────────────────────────────────

    [Fact]
    public void CathedralOfWar_EntersTapped()
    {
        var bus = new EventBus();
        var rep = new ReplacementBus();
        var zones = new ZoneService(bus, rep);

        var land = CathedralOfWarFactory.Create(
            _alice, replacements: rep);
        _alice.Zones.Hand.AddCard(land);
        land.SetZone(ZoneType.Hand);

        zones.MoveCardTo(land, ZoneType.Battlefield, controller: _alice);

        land.IsTapped.Should().BeTrue(
            "CR 614.1c — \"This land enters tapped.\"");
        land.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Exalted keyword marker ────────────────────────────────────────────

    [Fact]
    public void CathedralOfWar_HasExaltedKeywordMarker()
    {
        var land = CathedralOfWarFactory.Create(_alice);

        var exalted = land.Abilities.OfType<KeywordAbility>()
            .FirstOrDefault(k => k.Keyword == "Exalted");

        exalted.Should().NotBeNull("Exalted keyword marker must be present (CR 702.83).");
    }
}
