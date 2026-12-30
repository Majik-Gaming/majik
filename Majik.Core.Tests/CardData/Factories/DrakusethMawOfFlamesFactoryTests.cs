using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for the definition — Drakuseth, Maw of
/// Flames (Core Set 2020, {4}{R}{R}{R}). Legendary Creature — Dragon 7/7.
/// Oracle text (verified against Scryfall):
///   "Flying
///    Whenever Drakuseth attacks, it deals 4 damage to any target and 3 damage
///    to each of up to two other targets."
///
/// Covers the card's UNIQUE behaviour (the attack burn trigger) plus a single
/// identity assert. NamedCardFactory dispatch + well-formedness is covered for
/// every implemented card by CardFactoryContractTests — not re-asserted here.
///   - Identity: {4}{R}{R}{R}, 7/7, Legendary Creature — Dragon.
///   - Flying keyword marker (CR 702.9).
///   - One attack trigger carrying a 1..1 "any target" (4 damage) and a 0..2
///     "up to two other targets" (3 damage each). What it does is proved in
///     real games (DrakusethInAGameTests).
/// </summary>
[Trait("Color", "R")]
public class DrakusethMawOfFlamesFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Drakuseth_Identity_IsLegendaryDragon_SevenSeven()
    {
        var c = (Creature)NamedCardFactory.Create("Drakuseth, Maw of Flames", _alice);

        c.Name.Should().Be("Drakuseth, Maw of Flames");
        c.ManaCost.Should().Be("{4}{R}{R}{R}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        c.HasSubtype(CardSubtype.Dragon).Should().BeTrue();
        c.BasePower.Should().Be(7);
        c.BaseToughness.Should().Be(7);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // Trigger shape
    // -----------------------------------------------------------------------

    [Fact]
    public void Create_AttachesFlying()
    {
        var c = (Creature)NamedCardFactory.Create("Drakuseth, Maw of Flames", _alice);

        c.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword)
            .Should().Contain("Flying");
    }

    [Fact]
    public void HasOneAttackTrigger_WithTwoTargetRequests()
    {
        var c = (Creature)NamedCardFactory.Create("Drakuseth, Maw of Flames", _alice);

        var triggers = c.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1);

        var requests = triggers[0].TargetRequests;
        requests.Should().HaveCount(2,
            "one 'any target' clause plus 'each of up to two other targets'.");

        // First clause: 4 damage to a single mandatory any target.
        requests[0].MinTargets.Should().Be(1);
        requests[0].MaxTargets.Should().Be(1);

        // Up to two others, distinct from the first (CR 115.3).
        requests[1].MinTargets.Should().Be(0);
        requests[1].MaxTargets.Should().Be(2);
        requests[1].DistinctFromRequest.Should().Be(0);
    }
}
