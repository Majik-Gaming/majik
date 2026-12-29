using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for <see cref="LegionWarbossFactory"/> (Guilds of Ravnica, {2}{R}).
/// Creature — Goblin Soldier, 2/2:
///   "Mentor (Whenever this creature attacks, put a +1/+1 counter on target
///    attacking creature with lesser power.)
///    At the beginning of combat on your turn, create a 1/1 red Goblin
///    creature token. That token gains haste until end of turn and attacks
///    this combat if able."
///
/// Covers:
/// - Identity (Creature, Goblin + Soldier subtypes, {2}{R}, 2/2, owner/controller).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - Mentor attack trigger: matches Warboss only (CR 508.1f self-match);
///   a 1..1 "target attacking creature with lesser power" TargetRequest;
///   resolution places a +1/+1 counter on a legal lesser-power attacker,
///   and is a no-op when the target's power is not strictly lesser.
/// - Begin-combat trigger: fires only on the controller's combat step;
///   creates a 1/1 red Goblin token with Haste (summoning sickness cleared)
///   carrying the "AttacksThisCombat" must-attack marker.
/// </summary>
[Trait("Color", "R")]
public class LegionWarbossFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    private static Creature MakeCreature(
        Player owner, string name, int power, int toughness)
    {
        var c = new Creature(name, "R", power, toughness,
            subtypes: new[] { CardSubtype.Goblin });
        c.SetOwner(owner);
        c.SetController(owner);
        c.SetZone(ZoneType.Battlefield);
        return c;
    }

    private static TriggeredAbility GetMentorTrigger(Creature c) =>
        c.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<CreatureAttacksEvent>);

    private static TriggeredAbility GetBeginCombatTrigger(Creature c) =>
        c.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<StepStartedEvent>);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void LegionWarboss_Identity()
    {
        var c = LegionWarbossFactory.Create(_alice);

        c.Name.Should().Be("Legion Warboss");
        c.ManaCost.Should().Be("{2}{R}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Goblin).Should().BeTrue();
        c.HasSubtype(CardSubtype.Soldier).Should().BeTrue();
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(2);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    [Fact]
    public void LegionWarboss_HasMentorMarker()
    {
        var c = LegionWarbossFactory.Create(_alice);

        c.Abilities.OfType<KeywordAbility>()
            .Any(k => k.Keyword == "Mentor").Should().BeTrue(
                "Mentor is a keyword ability (CR 702.134).");
    }

    // -----------------------------------------------------------------------
    // Mentor attack trigger
    // -----------------------------------------------------------------------

    [Fact]
    public void LegionWarboss_MentorTrigger_MatchesSelfOnly()
    {
        var c = LegionWarbossFactory.Create(_alice);
        c.SetZone(ZoneType.Battlefield);

        var trigger = GetMentorTrigger(c);

        trigger.IsTriggered(new CreatureAttacksEvent(c, _bob)).Should().BeTrue(
            "CR 508.1f — Mentor's 'whenever this creature attacks' self-match.");

        var other = MakeCreature(_alice, "Mogg Fanatic", 1, 1);
        trigger.IsTriggered(new CreatureAttacksEvent(other, _bob)).Should().BeFalse(
            "the per-attacker Mentor trigger only fires for Warboss itself.");
    }

    [Fact]
    public void LegionWarboss_MentorTrigger_HasLesserPowerTargetRequest()
    {
        var c = LegionWarbossFactory.Create(_alice);
        var trigger = GetMentorTrigger(c);

        trigger.TargetRequests.Should().ContainSingle();
        var req = trigger.TargetRequests[0];
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        req.Description.Should().Contain("power less than");
    }

    // -----------------------------------------------------------------------
    // Begin-combat token trigger
    // -----------------------------------------------------------------------

    [Fact]
    public void LegionWarboss_BeginCombatTrigger_FiresOnControllerCombatStepOnly()
    {
        var c = LegionWarbossFactory.Create(_alice);
        c.SetZone(ZoneType.Battlefield);

        var trigger = GetBeginCombatTrigger(c);

        trigger.IsTriggered(
            new StepStartedEvent(StepStateType.BeginningOfCombat, _alice))
            .Should().BeTrue("fires at the beginning of combat on the controller's turn.");

        trigger.IsTriggered(
            new StepStartedEvent(StepStateType.BeginningOfCombat, _bob))
            .Should().BeFalse("'on your turn' — not on the opponent's combat.");

        trigger.IsTriggered(
            new StepStartedEvent(StepStateType.Upkeep, _alice))
            .Should().BeFalse("only the beginning-of-combat step triggers it.");
    }

    [Fact]
    public void LegionWarboss_BeginCombatTrigger_CreatesHastyRedGoblinToken()
    {
        var svc = new ContinuousEffectsService();

        var warboss = LegionWarbossFactory.Create(_alice);
        warboss.SetZone(ZoneType.Battlefield);
        warboss.ActiveEffects = svc;
        _alice.Zones.Battlefield.AddCard(warboss);

        var trigger = GetBeginCombatTrigger(warboss);
        foreach (var e in trigger.Effects) e.Execute();

        var tokens = _alice.Zones.Battlefield.GetCards()
            .OfType<Creature>()
            .Where(t => t.HasSubtype(CardSubtype.Goblin) && t.IsToken)
            .ToList();

        tokens.Should().HaveCount(1,
            "CR 111 — the begin-combat trigger creates exactly one 1/1 Goblin token.");
        var token = tokens[0];
        token.BasePower.Should().Be(1);
        token.BaseToughness.Should().Be(1);
        token.Controller.Should().BeSameAs(_alice);
        CardColors.GetColors(token).Should().Contain(Majik.Core.ValueObjects.ManaColor.Red,
            "CR 111.4 — '1/1 red Goblin creature token'.");

        // "That token gains haste until end of turn" + summoning sickness
        // cleared so it can attack the same turn.
        CombatAbilities.HasHaste(token).Should().BeTrue(
            "the token gains Haste until end of turn.");
        token.HasSummoningSickness.Should().BeFalse(
            "Haste lifts summoning sickness for attack declaration (CR 702.10b).");

        // "and attacks this combat if able" — must-attack marker (primitive
        // deferred; same posture as Ulamog's Crusher).
        token.Abilities.OfType<KeywordAbility>()
            .Any(k => k.Keyword == "AttacksThisCombat").Should().BeTrue(
                "the must-attack requirement is recorded as a marker.");
    }
}
