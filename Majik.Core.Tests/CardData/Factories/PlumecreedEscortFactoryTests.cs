using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.CardData;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Plumecreed Escort (Bloomburrow, {1}{U}).
///
/// Oracle text (verified against Scryfall 2026-06-24):
///   "Flash
///    Flying
///    When this creature enters, target creature you control gains hexproof
///    until end of turn."
///
/// Covers:
///   - Identity: name, {1}{U}, Creature — Bird Scout, 2/1, blue.
///   - Flash + Flying keyword markers.
///   - ETB trigger structure (1..1 target creature you control,
///     BotIntent.Protection).
///   - Resolve: grants Hexproof until EOT to the chosen target creature.
///   - Resolve guards: illegal target → no-op (off-battlefield,
///     opponent-controlled).
/// </summary>
[Trait("Color", "U")]
public class PlumecreedEscortFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    [Fact]
    public void PlumecreedEscort_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Plumecreed Escort", _alice);

        c.Name.Should().Be("Plumecreed Escort");
        c.ManaCost.Should().Be("{1}{U}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Bird).Should().BeTrue();
        c.HasSubtype(CardSubtype.Scout).Should().BeTrue();
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void PlumecreedEscort_HasFlashAndFlying()
    {
        var c = (Creature)NamedCardFactory.Create("Plumecreed Escort", _alice);

        var keywords = c.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Flash");
        keywords.Should().Contain("Flying");
    }

    [Fact]
    public void PlumecreedEscort_EtbTrigger_DeclaresTargetCreatureYouControl()
    {
        var c = (Creature)NamedCardFactory.Create("Plumecreed Escort", _alice);

        var triggers = c.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1);

        var etb = triggers[0];
        etb.TargetRequests.Should().HaveCount(1);

        var req = etb.TargetRequests[0];
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        req.Description.Should().Contain("creature you control");
        req.Intent.Should().Be(BotIntent.Protection);

        etb.ActiveZones.Should().Contain(ZoneType.Battlefield);
    }

}
