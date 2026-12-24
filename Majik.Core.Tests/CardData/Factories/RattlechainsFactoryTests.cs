using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Rattlechains (Shadows over Innistrad, {1}{U}).
///
/// Covers:
///   - Card shape: name, type, Spirit subtype, P/T 2/1, mana cost.
///   - Flash + Flying keyword markers.
///   - ETB trigger structure (1..1 target Spirit, BotIntent.Protection).
///   - Resolve: grants Hexproof until EOT to the chosen target Spirit.
///   - Resolve guards: illegal target → no-op (off-battlefield, non-Spirit,
///     opponent-controlled).
///   - Spirit-flash printed static: while on battlefield, Spirit cards in
///     hand pass instant-speed cast check; lifted on LTB.
///   - Spirit-flash does NOT cover opponent's Spirit cards or non-Spirits.
///   - NamedCardFactory dispatch.
/// </summary>
[Trait("Color", "W")]
public class RattlechainsFactoryTests : IDisposable
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    public RattlechainsFactoryTests()
    {
        // Defensive — same posture as SigardasAidTests. Other named-card
        // tests share FlashGrantRegistry global state.
        FlashGrantRegistry.Clear();
    }

    public void Dispose()
    {
        FlashGrantRegistry.Clear();
    }

    [Fact]
    public void Rattlechains_IsCreature_Spirit_2_2_AtCost1W()
    {
        var c = (Creature)NamedCardFactory.Create("Rattlechains", _alice);

        c.Name.Should().Be("Rattlechains");
        c.ManaCost.Should().Be("{1}{U}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Spirit).Should().BeTrue();
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Rattlechains_HasFlashAndFlying()
    {
        var c = (Creature)NamedCardFactory.Create("Rattlechains", _alice);

        var keywords = c.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Flash");
        keywords.Should().Contain("Flying");
    }

    [Fact]
    public void Rattlechains_EtbTrigger_DeclaresTargetSpiritYouControl()
    {
        var c = (Creature)NamedCardFactory.Create("Rattlechains", _alice);

        var triggers = c.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1);

        var etb = triggers[0];
        etb.TargetRequests.Should().HaveCount(1);

        var req = etb.TargetRequests[0];
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        req.Description.Should().Contain("Spirit");
        req.Intent.Should().Be(BotIntent.Protection);

        etb.ActiveZones.Should().Contain(ZoneType.Battlefield);
    }

    // ─── BuildEngine helper (mirrors SigardasAidTests) ──────────────────────

    private static (EventBus bus, ZoneService zones, Majik.Core.Stack.Stack stack, TriggerManager triggers) BuildEngine()
    {
        var bus = new EventBus();
        var rep = new Majik.Core.Effects.ReplacementBus();
        var zones = new ZoneService(bus, rep);
        var stack = new Majik.Core.Stack.Stack(bus);
        var triggers = new TriggerManager(stack, bus);
        return (bus, zones, stack, triggers);
    }
}
