using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Dominator Drone (Battle for Zendikar, {2}{B}).
///
/// Creature — Eldrazi Drone 3/2 (colorless — Devoid). Oracle text (verified
/// against Scryfall 2026-06-02):
///   "Devoid (This card has no color.)
///    Ingest (Whenever this creature deals combat damage to a player, that
///    player exiles the top card of their library.)
///    When this creature enters, if you control another colorless creature,
///    each opponent loses 2 life."
///
/// Covers:
///   - Card shape: name, Creature, Eldrazi + Drone subtypes, {2}{B}, 3/2.
///   - Devoid: colorless despite the {B} pip (CardColors.GetColors empty).
///   - Ingest combat trigger: damaging a player exiles the top of THEIR
///     library; damaging a creature does not fire; empty library is a no-op.
///   - ETB intervening-if drain (CR 603.4): "each opponent loses 2 life" only
///     when the controller controls ANOTHER colorless creature; the condition
///     gate is re-checked, the drain hits each opponent.
///   - NamedCardFactory dispatch.
/// </summary>
[Trait("Color", "C")]
public class DominatorDroneFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    [Fact]
    public void DominatorDrone_IsEldraziDrone_3_2_AtCost2B()
    {
        var c = DominatorDroneFactory.Create(_alice);

        c.Name.Should().Be("Dominator Drone");
        c.ManaCost.Should().Be("{2}{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Eldrazi).Should().BeTrue();
        c.HasSubtype(CardSubtype.Drone).Should().BeTrue();
        c.BasePower.Should().Be(3);
        c.BaseToughness.Should().Be(2);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void DominatorDrone_IsColorless_ViaDevoid()
    {
        var c = DominatorDroneFactory.Create(_alice);

        // CR 702.114 — Devoid: colorless despite the {B} pip.
        CardColors.GetColors(c).Should().BeEmpty(
            "Devoid makes Dominator Drone colorless regardless of the {B} pip");
        c.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Devoid");
    }

    [Fact]
    public void DominatorDrone_HasIngestKeywordMarker()
    {
        var c = DominatorDroneFactory.Create(_alice);

        c.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Ingest");
    }

    [Fact]
    public void DominatorDrone_HasIngestTrigger_AndEtbTrigger()
    {
        var c = DominatorDroneFactory.Create(_alice);

        var triggers = c.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(2, "Ingest combat trigger + ETB drain trigger");
        triggers.Should().OnlyContain(t => t.ActiveZones.Contains(ZoneType.Battlefield));
    }

    [Fact]
    public void NamedCardFactory_Dispatches_DominatorDrone()
    {
        var card = NamedCardFactory.Create("Dominator Drone", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Dominator Drone");
        card.HasSubtype(CardSubtype.Eldrazi).Should().BeTrue();
        card.HasSubtype(CardSubtype.Drone).Should().BeTrue();
        ((Creature)card).BasePower.Should().Be(3);
        ((Creature)card).BaseToughness.Should().Be(2);
    }

    // ─── Ingest (CR 701.34) ─────────────────────────────────────────────────

    [Fact]
    public void Ingest_CombatDamageToPlayer_ExilesTopOfTheirLibrary()
    {
        var bus = new EventBus();
        var stack = new Majik.Core.Stack.Stack(bus);
        var triggers = new TriggerManager(stack, bus);

        var topCard = new Creature("Llanowar Elves", "G", 1, 1) { Owner = _bob };
        _bob.Zones.Library.AddCard(topCard);
        topCard.SetZone(ZoneType.Library);

        var drone = DominatorDroneFactory.Create(_alice, triggers);
        _alice.Zones.Battlefield.AddCard(drone);
        drone.SetZone(ZoneType.Battlefield);

        bus.Publish(new CombatDamageDealtEvent(drone, _bob, 3));
        triggers.PutPendingTriggersOnStack(_alice);
        stack.Pop()!.Resolve();

        _bob.Zones.Exile.GetCards().Should().Contain(topCard,
            "the damaged player exiles the top card of THEIR library (Ingest)");
        _bob.Zones.Library.GetCards().Should().NotContain(topCard);
        topCard.Zone.Should().Be(ZoneType.Exile);
    }

    [Fact]
    public void Ingest_CombatDamageToCreature_DoesNotFire()
    {
        var bus = new EventBus();
        var stack = new Majik.Core.Stack.Stack(bus);
        var triggers = new TriggerManager(stack, bus);

        var topCard = new Creature("Llanowar Elves", "G", 1, 1) { Owner = _bob };
        _bob.Zones.Library.AddCard(topCard);
        topCard.SetZone(ZoneType.Library);

        var blocker = new Creature("Grizzly Bears", "1G", 2, 2) { Owner = _bob };
        _bob.Zones.Battlefield.AddCard(blocker);
        blocker.SetZone(ZoneType.Battlefield);

        var drone = DominatorDroneFactory.Create(_alice, triggers);
        _alice.Zones.Battlefield.AddCard(drone);
        drone.SetZone(ZoneType.Battlefield);

        bus.Publish(new CombatDamageDealtEvent(drone, blocker, 3));
        triggers.PutPendingTriggersOnStack(_alice);

        stack.IsEmpty.Should().BeTrue("Ingest only fires on damage to a player");
        _bob.Zones.Library.GetCards().Should().Contain(topCard);
    }

    [Fact]
    public void Ingest_EmptyLibrary_IsNoOp()
    {
        var bus = new EventBus();
        var stack = new Majik.Core.Stack.Stack(bus);
        var triggers = new TriggerManager(stack, bus);

        var drone = DominatorDroneFactory.Create(_alice, triggers);
        _alice.Zones.Battlefield.AddCard(drone);
        drone.SetZone(ZoneType.Battlefield);

        bus.Publish(new CombatDamageDealtEvent(drone, _bob, 3));
        triggers.PutPendingTriggersOnStack(_alice);
        var act = () => stack.Pop()!.Resolve();

        act.Should().NotThrow("exiling from an empty library is simply a no-op");
        _bob.Zones.Exile.GetCards().Should().BeEmpty();
    }

    // CR 603.4: another colorless creature must be under the Drone's controller.
    [Theory]
    [InlineData(null, false, 20)]
    [InlineData("Grizzly Bears", false, 20)]
    [InlineData("Memnite", true, 20)]
    [InlineData("Memnite", false, 18)]
    public async Task EntryDrainsEachOpponentOnlyWithAnotherColorlessCreatureYouControl(
        string? other, bool opponentControlsIt, int opponentLife)
    {
        using var game = new TestGame(carol: new());
        if (other is not null) game.Place(opponentControlsIt ? game.Bob : game.Alice, other);

        game.Enter(game.Alice, "Dominator Drone");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        game.Bob.LifeTotal.Should().Be(opponentLife);
        game.Players[2].LifeTotal.Should().Be(opponentLife);
    }

    [Fact]
    public async Task AnotherCreatureEnteringDoesNotTriggerTheDrone()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Dominator Drone");

        game.Enter(game.Alice, "Memnite");
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task EntryRechecksTheConditionWhenItResolves()
    {
        using var game = new TestGame();
        var other = game.Place(game.Alice, "Memnite");
        game.Enter(game.Alice, "Dominator Drone");
        game.Leave(other, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(20);
    }
}
