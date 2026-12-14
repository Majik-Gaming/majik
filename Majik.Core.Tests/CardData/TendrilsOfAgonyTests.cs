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
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Tendrils of Agony (Scourge, {2}{B}{B}, Sorcery).
///
/// Oracle: "Target player loses 2 life and you gain 2 life. Storm
/// (When you cast this spell, copy it for each spell cast before it this
/// turn. You may choose new targets for the copies.)"
///
/// Coverage:
/// - Identity (name, type, cost, colour) + NamedCardFactory dispatch.
/// - Structural Storm trigger attached (CR 702.40).
/// - Life-swing resolution against the chosen player.
/// - The storm copies are proved in real games (<c>StormInAGameTests</c>).
/// </summary>
public class TendrilsOfAgonyTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // ---------------------------------------------------------------
    // Identity / dispatch
    // ---------------------------------------------------------------

    [Fact]
    public void Create_HasSorceryShape_BlackDoubleCost()
    {
        var t = TendrilsOfAgonyFactory.Create(_alice);

        t.Name.Should().Be("Tendrils of Agony");
        t.HasType(CardType.Sorcery).Should().BeTrue();
        t.ManaCost.Should().Be("{2}{B}{B}");
        t.ManaCostValue.TotalValue.Should().Be(4);
        CardColors.GetColors(t).Should().Contain(ManaColor.Black);
        t.Owner.Should().BeSameAs(_alice);
        t.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_DispatchByName_ReturnsTendrilsShape()
    {
        var dispatched = NamedCardFactory.Create("Tendrils of Agony", _alice);

        dispatched.Should().BeOfType<Sorcery>();
        dispatched.Name.Should().Be("Tendrils of Agony");
        dispatched.HasType(CardType.Sorcery).Should().BeTrue();
        dispatched.ManaCost.Should().Be("{2}{B}{B}");
    }

    // ---------------------------------------------------------------
    // Structural shape — Storm trigger attached
    // ---------------------------------------------------------------

    [Fact]
    public void Card_HasStructuralStormTrigger()
    {
        var t = TendrilsOfAgonyFactory.Create(_alice);

        var triggers = t.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1, "Tendrils of Agony prints one triggered ability — Storm.");

        var storm = triggers[0];
        storm.Source.Should().BeSameAs(t);
        storm.Controller.Should().BeSameAs(_alice);
        storm.ActiveZones.Should().Contain(ZoneType.Stack,
            "Storm functions on the stack (CR 702.40a).");
        storm.Condition.EventType.Should().Be(typeof(SpellCastEvent));
    }

    // ---------------------------------------------------------------
    // Life-swing resolution
    // ---------------------------------------------------------------

    [Fact]
    public void BuildDefinition_TargetPlayer_LosesTwo_ControllerGainsTwo()
    {
        var def = TendrilsOfAgonyFactory.BuildDefinition(
            controller: _alice,
            targetResolver: raw => raw);

        def.TargetRequests.Should().HaveCount(1);
        def.TargetRequests[0].Description.Should().Be("target player");
        def.Modes.Should().BeEmpty();
        def.HasVariableX.Should().BeFalse();

        var effects = def.EffectFactory(new ChosenSpellParams(
            ModeIndex: null, X: null,
            Targets: new IReadOnlyList<object>[] { new object[] { _bob } },
            Mana: PaymentPlan.Empty));

        foreach (var e in effects) e.Execute();

        _bob.LifeTotal.Should().Be(18, "the target player loses 2 life");
        _alice.LifeTotal.Should().Be(22, "controller gains 2 life");
    }
}
