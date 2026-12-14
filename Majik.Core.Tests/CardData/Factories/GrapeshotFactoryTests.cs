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

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Grapeshot (Time Spiral / many reprints, {1}{R}, Sorcery).
///
/// Oracle: "Grapeshot deals 1 damage to any target.
///          Storm (When you cast this spell, copy it for each spell cast
///          before it this turn. You may choose new targets for the copies.)"
///
/// Coverage:
/// - Identity (name, type {1}{R}, MV 2, red colour) + NamedCardFactory dispatch.
/// - Structural Storm trigger attached (CR 702.39 / CR 702.40).
/// - Resolve body deals 1 damage to a chosen player target.
/// - Resolve body deals 1 damage to a chosen creature target.
/// - The storm copies are proved in real games (<c>StormInAGameTests</c>).
/// </summary>
[Trait("Color", "R")]
public class GrapeshotFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // ---------------------------------------------------------------
    // Identity / dispatch
    // ---------------------------------------------------------------

    [Fact]
    public void Grapeshot_Identity_SorceryAt1R()
    {
        var gs = GrapeshotFactory.Create(_alice);

        gs.Name.Should().Be("Grapeshot");
        gs.HasType(CardType.Sorcery).Should().BeTrue();
        gs.ManaCost.Should().Be("{1}{R}");
        gs.ManaCostValue.TotalValue.Should().Be(2);
        CardColors.GetColors(gs).Should().Contain(ManaColor.Red);
        gs.Owner.Should().BeSameAs(_alice);
        gs.Controller.Should().BeSameAs(_alice);
    }
    // ---------------------------------------------------------------
    // Structural shape — Storm trigger attached (CR 702.39)
    // ---------------------------------------------------------------

    [Fact]
    public void Grapeshot_HasStructuralStormTrigger()
    {
        var gs = GrapeshotFactory.Create(_alice);

        var triggers = gs.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1, "Grapeshot prints one triggered ability — Storm.");

        var storm = triggers[0];
        storm.Source.Should().BeSameAs(gs);
        storm.Controller.Should().BeSameAs(_alice);
        storm.ActiveZones.Should().Contain(ZoneType.Stack,
            "Storm functions on the stack (CR 702.39a).");
        storm.Condition.EventType.Should().Be(typeof(SpellCastEvent));
    }

    [Fact]
    public void StormTrigger_Condition_MatchesOnlyThisCardsSpellCastEvent()
    {
        var gs = GrapeshotFactory.Create(_alice);
        var trigger = gs.Abilities.OfType<TriggeredAbility>().Single();

        var other = new Sorcery("Other Spell", "{R}");
        other.SetOwner(_alice);
        var otherSpell = new Majik.Core.Spells.Spell(other, _alice);

        var selfSpell = new Majik.Core.Spells.Spell(gs, _alice);

        var cond = trigger.Condition;
        cond.Matches(new SpellCastEvent(selfSpell), trigger).Should().BeTrue();
        cond.Matches(new SpellCastEvent(otherSpell), trigger).Should().BeFalse();
    }

    // ---------------------------------------------------------------
    // Spell definition shape — "any target", 1 damage
    // ---------------------------------------------------------------

    [Fact]
    public void BuildSpellDefinition_HasSingleAnyTargetRequest()
    {
        var def = GrapeshotFactory.BuildSpellDefinition(resolver: x => x);

        def.TargetRequests.Should().HaveCount(1);
        var req = def.TargetRequests[0];
        req.Description.Should().Be("any target");
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        def.HasVariableX.Should().BeFalse();
        def.Modes.Should().BeEmpty();
    }

    [Fact]
    public void Resolve_DealsOneDamageToPlayerTarget()
    {
        var def = GrapeshotFactory.BuildSpellDefinition(resolver: x => x);
        var chosen = new ChosenSpellParams(
            ModeIndex: null,
            X: null,
            Targets: new[] { (IReadOnlyList<object>)new object[] { _bob } },
            Mana: PaymentPlan.Empty);

        var effects = def.EffectFactory(chosen);
        foreach (var e in effects) e.Execute();

        _bob.LifeTotal.Should().Be(19, "Grapeshot deals 1 damage to any target");
    }

    [Fact]
    public void Resolve_DealsOneDamageToCreatureTarget()
    {
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2,
            Array.Empty<CardSupertype>(), Array.Empty<CardSubtype>());
        bear.SetOwner(_bob);
        bear.SetController(_bob);
        bear.SetZone(ZoneType.Battlefield);
        _bob.Zones.Battlefield.AddCard(bear);

        var def = GrapeshotFactory.BuildSpellDefinition(resolver: x => x);
        var chosen = new ChosenSpellParams(
            ModeIndex: null,
            X: null,
            Targets: new[] { (IReadOnlyList<object>)new object[] { bear } },
            Mana: PaymentPlan.Empty);

        var effects = def.EffectFactory(chosen);
        foreach (var e in effects) e.Execute();

        bear.Damage.Should().Be(1, "Grapeshot deals 1 damage to target creature");
        _bob.LifeTotal.Should().Be(20, "player untouched when targeting creature");
    }
}
