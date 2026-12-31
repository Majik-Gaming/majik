using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// End-to-end tests for Stensia Masquerade (Shadows over Innistrad,
/// Enchantment {2}{R}).
///   "Attacking creatures you control have first strike.
///    Whenever a Vampire you control deals combat damage to a player, put a
///    +1/+1 counter on it."
///
/// Validates:
///   * Card identity (Enchantment at {2}{R}) + dispatcher entry.
///   * The combat-damage trigger fires only for a Vampire YOU control that
///     deals combat damage to a PLAYER, and the +1/+1 counter lands on that
///     Vampire (the damage source), not the enchantment.
///   * Negative gates: non-Vampire, opponent-controlled Vampire, and
///     damage-to-a-creature all fail to trigger.
///   * The "attacking creatures you control have first strike" static grants
///     First strike only while the creature is a declared attacker.
/// </summary>
[Trait("Color", "R")]
public class StensiaMasqueradeDefinitionTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private Creature NewVampire(string name, Player controller, int power = 2, int toughness = 2)
    {
        var c = new Creature(name, "{1}{B}", power, toughness, subtypes: new[] { CardSubtype.Vampire });
        c.SetOwner(controller);
        c.SetController(controller);
        controller.Zones.Battlefield.AddCard(c);
        c.SetZone(ZoneType.Battlefield);
        return c;
    }

    private static void PlaceOnBattlefield(Permanent card, Player controller)
    {
        controller.Zones.Battlefield.AddCard(card);
        card.SetZone(ZoneType.Battlefield);
    }

    [Fact]
    public void StensiaMasquerade_IsEnchantment_AtCost2R()
    {
        var card = (Enchantment)NamedCardFactory.Create("Stensia Masquerade", _alice);

        card.Name.Should().Be("Stensia Masquerade");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.ManaCost.Should().Be("{2}{R}");
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public async Task Trigger_ControlledVampire_HitsPlayer_PutsCounterOnTheVampire()
    {
        var card = (Enchantment)NamedCardFactory.Create("Stensia Masquerade", _alice);
        PlaceOnBattlefield(card, _alice);

        var vamp = NewVampire("Vampire Nighthawk", _alice);

        var trigger = card.Abilities.OfType<TriggeredAbility>().Single();
        var dmg = new CombatDamageDealtEvent(vamp, _bob, amount: 2);
        trigger.IsTriggered(dmg).Should().BeTrue(
            "a Vampire you control dealt combat damage to a player (CR 510 / CR 603.1)");

        await trigger.ResolveAsync(null, _game.Context(_alice));

        vamp.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1,
            "\"put a +1/+1 counter on it\" targets the Vampire (the damage source), not the enchantment (CR 122.1)");
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0,
            "the counter goes on the Vampire, not on Stensia Masquerade");
    }

    [Fact]
    public void Trigger_NonVampire_DoesNotFire()
    {
        var card = (Enchantment)NamedCardFactory.Create("Stensia Masquerade", _alice);
        PlaceOnBattlefield(card, _alice);

        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        bear.SetOwner(_alice);
        bear.SetController(_alice);
        PlaceOnBattlefield(bear, _alice);

        var trigger = card.Abilities.OfType<TriggeredAbility>().Single();
        trigger.IsTriggered(new CombatDamageDealtEvent(bear, _bob, amount: 2)).Should().BeFalse(
            "the source isn't a Vampire");
    }

    [Fact]
    public void Trigger_OpponentControlledVampire_DoesNotFire()
    {
        var card = (Enchantment)NamedCardFactory.Create("Stensia Masquerade", _alice);
        PlaceOnBattlefield(card, _alice);

        var enemyVamp = NewVampire("Bob's Vampire", _bob);

        var trigger = card.Abilities.OfType<TriggeredAbility>().Single();
        trigger.IsTriggered(new CombatDamageDealtEvent(enemyVamp, _alice, amount: 2)).Should().BeFalse(
            "\"a Vampire YOU control\" — an opponent's Vampire doesn't trigger (CR 109.4)");
    }

    [Fact]
    public void Trigger_DamageToCreature_DoesNotFire()
    {
        var card = (Enchantment)NamedCardFactory.Create("Stensia Masquerade", _alice);
        PlaceOnBattlefield(card, _alice);

        var vamp = NewVampire("Vampire Nighthawk", _alice);
        var blocker = new Creature("Wall", "{2}", 0, 4);
        blocker.SetOwner(_bob);
        blocker.SetController(_bob);
        PlaceOnBattlefield(blocker, _bob);

        var trigger = card.Abilities.OfType<TriggeredAbility>().Single();
        trigger.IsTriggered(new CombatDamageDealtEvent(vamp, (ICard)blocker, amount: 2)).Should().BeFalse(
            "\"combat damage to a player\" — damage to a creature doesn't trigger (CR 510.1c)");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstStrikeChangesCombatOnlyForItsControllersAttackers(bool friendly)
    {
        var seat = new TestSeat(Deck: ["Forest"]);
        using var game = new TestGame(seat, seat);
        var active = friendly ? game.Alice : game.Bob;
        var defender = friendly ? game.Bob : game.Alice;
        game.Place(game.Alice, "Stensia Masquerade");
        var attacker = (Permanent)game.Place(active, "Grizzly Bears");
        var blocker = (Permanent)game.Place(defender, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        CombatAbilities.HasFirstStrike(attacker).Should().BeFalse();
        game.Script(active).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, attacker)]));

        await game.RunTurnAsync(active);

        blocker.Zone.Should().Be(ZoneType.Graveyard);
        attacker.Zone.Should().Be(friendly ? ZoneType.Battlefield : ZoneType.Graveyard);
        CombatAbilities.HasFirstStrike(attacker).Should().BeFalse();
    }
}
