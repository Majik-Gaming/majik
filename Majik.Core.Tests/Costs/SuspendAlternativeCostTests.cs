using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Costs;

/// <summary>CR 702.62a: the suspend cost and the spell cast by the last-counter ability.</summary>
public class SuspendAlternativeCostTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    [Fact]
    public void CanCastFor_CardInOwnersHand_ReturnsTrue()
    {
        var bolt = new Sorcery("Rift Bolt", "{2}{R}");
        bolt.SetOwner(_alice);
        _game.Place(_alice, bolt, ZoneType.Hand);

        var suspend = new SuspendAlternativeCost(1, ManaCost.Parse("R"));

        suspend.CanCastFor(bolt, _alice).Should().BeTrue();
    }

    [Fact]
    public void CanCastFor_CardNotInHand_ReturnsFalse()
    {
        var bolt = new Sorcery("Rift Bolt", "{2}{R}");
        bolt.SetOwner(_alice);
        _game.Place(_alice, bolt, ZoneType.Graveyard);

        var suspend = new SuspendAlternativeCost(1, ManaCost.Parse("R"));

        suspend.CanCastFor(bolt, _alice).Should().BeFalse(
            "suspend is paid from the hand (CR 702.62b).");
    }

    [Fact]
    public void CanCastFor_DifferentOwner_ReturnsFalse()
    {
        var bolt = new Sorcery("Rift Bolt", "{2}{R}");
        bolt.SetOwner(_alice);
        _game.Place(_alice, bolt, ZoneType.Hand);

        var suspend = new SuspendAlternativeCost(1, ManaCost.Parse("R"));

        suspend.CanCastFor(bolt, _bob).Should().BeFalse(
            "only the card's owner may suspend it.");
    }

    [Fact]
    public void Description_FormatsAsSuspendNCost()
    {
        var suspend = new SuspendAlternativeCost(3, ManaCost.Parse("1R"));

        suspend.Description.Should().StartWith("Suspend 3—");
        suspend.AlternativeManaCost.TotalValue.Should().Be(2);
    }

    [Fact]
    public void Constructor_NegativeN_Throws()
    {
        var act = () => new SuspendAlternativeCost(-1, ManaCost.Parse("R"));
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void TimeCounter_IsPublic()
    {
        // Sanity: CounterType.Time is defined and reachable from consumers.
        CounterType.Time.Should().NotBeNull();
        CounterType.Time.Name.Should().Be("Time");
    }

    [Fact]
    public void CastFromExileAlternativeCost_IsSuspendCast_DefaultsFalse()
    {
        var alt = new CastFromExileAlternativeCost("Generic", ManaCost.Parse("0"));
        alt.IsSuspendCast.Should().BeFalse();
    }

    [Fact]
    public void CastFromExileAlternativeCost_IsSuspendCast_HonoursConstructorFlag()
    {
        var alt = new CastFromExileAlternativeCost(
            "Suspend resolved (CR 702.62d)", ManaCost.Parse("0"), isSuspendCast: true);
        alt.IsSuspendCast.Should().BeTrue();
    }

    [Fact]
    public void SuspendHasteEffect_GrantsHaste_WhileCreatureOnBattlefield()
    {
        // CR 702.62a — a creature cast via suspend gains haste until it
        // leaves the battlefield. The continuous effect grants Haste in
        // Layer 6 (Abilities) while target.Zone == Battlefield.
        var grizzly = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        grizzly.SetOwner(_alice);
        grizzly.SetController(_alice);
        _game.Place(_alice, grizzly);

        var effects = _game.Services.Effects;
        grizzly.ActiveEffects = effects;
        effects.Register(AbilityEffects.GrantUntilYouLoseControl(grizzly, "Haste", _alice));

        var chars = effects.Compute(grizzly);
        chars.Keywords.Should().Contain("Haste",
            "the haste grant is active while the creature is on the battlefield (CR 702.62a).");
    }

    [Fact]
    public void SuspendHasteEffect_DropsOnLeaveBattlefield()
    {
        var grizzly = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        grizzly.SetOwner(_alice);
        grizzly.SetController(_alice);
        _game.Place(_alice, grizzly);

        var effects = _game.Services.Effects;
        grizzly.ActiveEffects = effects;
        var haste = AbilityEffects.GrantUntilYouLoseControl(grizzly, "Haste", _alice);
        effects.Register(haste);

        effects.Compute(grizzly).Keywords.Should().Contain("Haste");

        // Creature dies → goes to graveyard. The effect self-deactivates
        // via IsActive(); Prune drops it.
        _game.Services.Zones.MoveCard(grizzly, ZoneType.Battlefield, ZoneType.Graveyard);
        haste.IsActive().Should().BeFalse();

        effects.Prune();
        effects.Compute(grizzly).Keywords.Should().NotContain("Haste");
    }

    [Fact]
    public void SuspendHasteEffect_StaysActive_WhileOnStack()
    {
        // Pre-resolve: the spell is on the stack. The grant attaches at
        // cast time so it's in place the instant the permanent ETBs.
        var grizzly = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        grizzly.SetOwner(_alice);
        grizzly.SetController(_alice);
        _game.Place(_alice, grizzly, ZoneType.Stack);

        var haste = AbilityEffects.GrantUntilYouLoseControl(grizzly, "Haste", _alice);
        haste.IsActive().Should().BeTrue("the grant rides from the spell into the permanent (CR 702.62a).");
    }
}
