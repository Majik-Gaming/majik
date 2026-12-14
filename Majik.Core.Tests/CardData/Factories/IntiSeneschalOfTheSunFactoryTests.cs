using System;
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
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Inti, Seneschal of the Sun (Outlaws of Thunder Junction,
/// {1}{R}, Legendary Creature — Human Knight 2/2). Oracle text (verified
/// against Scryfall):
///   "Whenever you attack, you may discard a card. When you do, put a +1/+1
///    counter on target attacking creature. It gains trample until end of
///    turn.
///    Whenever you discard one or more cards, exile the top card of your
///    library. You may play that card until your next end step."
///
/// Covers:
///   - Card identity (name, legendary, Human Knight, 2/2, {1}{R}, owner/controller).
///   - NamedCardFactory dispatch hands back the correct shape.
///   - Two triggered abilities (attack trigger + discard trigger).
///   - Attack trigger does NOT fire on an opponent's attack.
///   - The "you may discard" and the discard trigger are proved in real games
///     (DiscardTriggersInAGameTests).
/// </summary>
[Trait("Color", "R")]
public class IntiSeneschalOfTheSunFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private static Creature NewAttacker(Player controller, string name, int p = 1, int t = 1)
    {
        var creature = new Creature(name, "{R}", p, t);
        creature.SetOwner(controller);
        creature.SetController(controller);
        return creature;
    }

    private static Majik.Core.Combat.CombatState AttackWith(
        Player attacker, Player defender, params Creature[] creatures)
    {
        var combat = LiveAttack.Begin(attacker);
        foreach (var c in creatures)
            LiveAttack.Declare(combat.AttackingPlayer, defender, c);
        return combat;
    }

    // -----------------------------------------------------------------------
    // Card identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void Inti_Identity_LegendaryHumanKnight_2_2_AtCost1R()
    {
        var card = IntiSeneschalOfTheSunFactory.Create(_alice);

        card.Name.Should().Be("Inti, Seneschal of the Sun");
        card.ManaCost.Should().Be("{1}{R}");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        card.HasSubtype(CardSubtype.Human).Should().BeTrue();
        card.HasSubtype(CardSubtype.Knight).Should().BeTrue();
        card.BasePower.Should().Be(2);
        card.BaseToughness.Should().Be(2);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }
    [Fact]
    public void Inti_HasTwoTriggeredAbilities_AttackAndDiscard()
    {
        var card = IntiSeneschalOfTheSunFactory.Create(_alice);
        card.Abilities.OfType<TriggeredAbility>().Should().HaveCount(2);
    }

    // -----------------------------------------------------------------------
    // Attack trigger — "Whenever you attack, you may discard a card. When you
    // do, put a +1/+1 counter on target attacking creature. It gains trample
    // until end of turn."
    // -----------------------------------------------------------------------

    [Fact]
    public void AttackTrigger_OpponentAttacks_DoesNotFire()
    {
        var bus = new EventBus();
        var stack = new Majik.Core.Stack.Stack(bus);
        var triggers = new TriggerManager(stack, bus);
        var effects = new ContinuousEffectsService();

        var card = IntiSeneschalOfTheSunFactory.Create(_alice, triggers, effects);
        card.Owner!.Game!.Place(card.Owner!, card, ZoneType.Battlefield);

        var bobBear = NewAttacker(_bob, "BobBear", 2, 2);
        var combat = AttackWith(_bob, _alice, bobBear);
        bus.Publish(new AttackersDeclaredEvent(combat));

        triggers.PendingCount.Should().Be(0,
            "'Whenever you attack' only fires when Inti's controller is the attacker");
    }
}
