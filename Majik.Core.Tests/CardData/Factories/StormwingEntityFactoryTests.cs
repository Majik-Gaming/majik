using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Stormwing Entity (Strixhaven, {3}{U}{U}).
///
/// Card: Creature — Elemental 3/3 (verified against Scryfall).
///   "This spell costs {2}{U} less to cast if you've cast an instant or
///    sorcery spell this turn.
///    Flying
///    Prowess (Whenever you cast a noncreature spell, this creature gets
///    +1/+1 until end of turn.)
///    When this creature enters, scry 2."
///
/// Covers the printed shape: identity, flying, the prowess cast trigger, and the
/// enters trigger. What it does in a game (cost, prowess, scry) is proved in
/// Majik.Core.Api.Tests/TurnHistoryCostModifiersInAGameTests.
/// </summary>
[Trait("Color", "U")]
public class StormwingEntityFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void StormwingEntity_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Stormwing Entity", _alice);

        c.Name.Should().Be("Stormwing Entity");
        c.ManaCost.Should().Be("{3}{U}{U}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Elemental).Should().BeTrue();
        c.Power.Should().Be(3);
        c.Toughness.Should().Be(3);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // -----------------------------------------------------------------------
    // Flying
    // -----------------------------------------------------------------------

    [Fact]
    public void StormwingEntity_HasFlyingMarker()
    {
        var c = (Creature)NamedCardFactory.Create("Stormwing Entity", _alice);

        c.Abilities.OfType<KeywordAbility>()
            .Any(k => k.Keyword == "Flying")
            .Should().BeTrue("Stormwing Entity has Flying");
    }

    // -----------------------------------------------------------------------
    // Prowess
    // -----------------------------------------------------------------------

    [Fact]
    public void TheGeneratedCardWiresProwess()
    {
        var c = (Creature)NamedCardFactory.Create("Stormwing Entity", _alice);

        c.Abilities.OfType<TriggeredAbility>()
            .Should().Contain(t => t.Condition is EventTriggerCondition<SpellCastEvent>);
    }

    // -----------------------------------------------------------------------
    // ETB scry 2
    // -----------------------------------------------------------------------

    [Fact]
    public void HasEtbTrigger()
    {
        var c = (Creature)NamedCardFactory.Create("Stormwing Entity", _alice);

        var scryTwo = new EffectDef.LibraryLook(LibraryOperation.Scry, QuantityDef.Of(2));
        c.Definition!.Faces[0].Abilities.OfType<TriggeredAbilityDef>()
            .Should().Contain(t => t.When is TriggerDef.EntersSelf && t.Effect == scryTwo);
    }
}
