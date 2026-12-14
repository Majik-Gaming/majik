using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Brain Freeze (Scourge, {1}{U}, Instant).
///
/// Oracle: "Target player mills three cards. Storm (When you cast this
/// spell, copy it for each spell cast before it this turn. You may
/// choose new targets for the copies.)"
///
/// Coverage:
/// - Identity (name, type, cost, colour) + NamedCardFactory dispatch.
/// - Structural Storm trigger attached (CR 702.40).
/// - Mill 3 resolves against the chosen target player.
/// - The storm copies are proved in real games (<c>StormInAGameTests</c>).
/// </summary>
// Brain Freeze is not in the card data, so no game can build it by name: these
// tests call its factory.
public class BrainFreezeTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // ---------------------------------------------------------------
    // Identity / dispatch
    // ---------------------------------------------------------------

    [Fact]
    public void Create_HasInstantShape_OneGenericOneBlue()
    {
        var bf = BrainFreezeFactory.Create(_alice);

        bf.Name.Should().Be("Brain Freeze");
        bf.HasType(CardType.Instant).Should().BeTrue();
        bf.ManaCost.Should().Be("{1}{U}");
        bf.ManaCostValue.TotalValue.Should().Be(2);
        CardColors.GetColors(bf).Should().Contain(ManaColor.Blue);
        bf.Owner.Should().BeSameAs(_alice);
        bf.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchByName_ReturnsBrainFreezeShape()
    {
        var dispatched = NamedCardFactory.Create("Brain Freeze", _alice);

        dispatched.Should().BeOfType<Instant>();
        dispatched.Name.Should().Be("Brain Freeze");
        dispatched.HasType(CardType.Instant).Should().BeTrue();
        dispatched.ManaCost.Should().Be("{1}{U}");
    }

    // ---------------------------------------------------------------
    // Structural shape — Storm trigger attached
    // ---------------------------------------------------------------

    [Fact]
    public void Card_HasStructuralStormTrigger()
    {
        var bf = BrainFreezeFactory.Create(_alice);

        var triggers = bf.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1, "Brain Freeze prints one triggered ability — Storm.");

        var storm = triggers[0];
        storm.Source.Should().BeSameAs(bf);
        storm.Controller.Should().BeSameAs(_alice);
        storm.ActiveZones.Should().Contain(ZoneType.Stack,
            "Storm functions on the stack (CR 702.40a).");
        storm.Condition.EventType.Should().Be(typeof(SpellCastEvent));
    }

    [Fact]
    public void StormTrigger_Condition_MatchesOnlyThisCardsSpellCastEvent()
    {
        var bf = BrainFreezeFactory.Create(_alice);
        var trigger = bf.Abilities.OfType<TriggeredAbility>().Single();

        var other = new Instant("Other Spell", "{U}");
        other.SetOwner(_alice);
        var otherSpell = new Majik.Core.Spells.Spell(other, _alice);

        var selfSpell = new Majik.Core.Spells.Spell(bf, _alice);

        var cond = trigger.Condition;
        cond.Matches(new SpellCastEvent(selfSpell), trigger).Should().BeTrue();
        cond.Matches(new SpellCastEvent(otherSpell), trigger).Should().BeFalse();
    }

    // ---------------------------------------------------------------
    // Mill resolution
    // ---------------------------------------------------------------

    [Fact]
    public void BuildDefinition_TargetPlayer_MillsThree()
    {
        // Seed Bob's library with 5 cards so we can verify exactly 3 mill.
        for (int i = 0; i < 5; i++)
        {
            var c = new Instant($"Junk{i}", "{U}");
            _game.Place(_bob, c, ZoneType.Library);
        }

        var def = BrainFreezeFactory.BuildDefinition(targetResolver: raw => raw);

        def.TargetRequests.Should().HaveCount(1);
        def.TargetRequests[0].Description.Should().Be("target player");
        def.Modes.Should().BeEmpty();
        def.HasVariableX.Should().BeFalse();

        // Drive resolution with Bob as the chosen target.
        var effects = def.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null,
            Targets: new IReadOnlyList<object>[] { new object[] { _bob } },
            Mana: PaymentPlan.Empty));

        foreach (var e in effects) e.Execute();

        _bob.Zones.Library.Count.Should().Be(2);
        _bob.Zones.Graveyard.Count.Should().Be(3);
    }
}
