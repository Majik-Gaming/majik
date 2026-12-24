using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Vapor Snag.
///
/// Coverage:
/// - Vapor Snag: card shape, NamedCardFactory dispatch.
/// - Vapor Snag: creature returns to hand, controller loses 1 life.
/// - Vapor Snag: target not on battlefield at resolution → no-op, no life loss.
/// </summary>
public class VaporSnagTests
{
    private readonly EventBus _bus = new();
    private readonly Majik.Core.Stack.Stack _stack;
    private readonly SpellCastFlow _flow;
    private readonly ZoneService _zones;
    private readonly StackResolver _resolver;
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    public VaporSnagTests()
    {
        _stack = new Majik.Core.Stack.Stack(_bus);
        _zones = new ZoneService(_bus);
        _flow = new SpellCastFlow(_stack, _zones, _bus);
        _resolver = new StackResolver(_bus, _zones);
    }

    // ── Vapor Snag shape ─────────────────────────────────────────────────────

    [Fact]
    public void VaporSnag_Create_HasInstantShape_Blue()
    {
        var vs = VaporSnagFactory.Create(_alice);

        vs.Name.Should().Be("Vapor Snag");
        vs.HasType(CardType.Instant).Should().BeTrue();
        CardColors.GetColors(vs).Should().Contain(ManaColor.Blue);
        vs.Owner.Should().Be(_alice);
        vs.Controller.Should().Be(_alice);
        vs.ManaCostValue.TotalValue.Should().Be(1, because: "single {U} pip");
    }

    [Fact]
    public void VaporSnag_NamedCardFactory_ReturnsCorrectShape()
    {
        var card = NamedCardFactory.Create("Vapor Snag", _alice);

        card.Should().BeOfType<Instant>();
        card.Name.Should().Be("Vapor Snag");
        card.HasType(CardType.Instant).Should().BeTrue();
    }

    // ── Vapor Snag resolve effect ─────────────────────────────────────────────

    [Fact]
    public async Task VaporSnag_Resolve_CreatureReturnedToOwnerHand_ControllerLoses1Life()
    {
        // Bob controls a Grizzly Bears that he also owns.
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2)
        { Owner = _bob, Controller = _bob };
        bear.SetZone(ZoneType.Battlefield);
        _bob.Zones.Battlefield.AddCard(bear);

        // Alice casts Vapor Snag targeting Bob's bear.
        var vs = VaporSnagFactory.Create(_alice);
        vs.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(vs);

        var agent = new ScriptedAgent();
        agent.QueueTargets(new[] { (object)bear });
        agent.QueueMana(PaymentAnswer.Proposed);
        var ctx = new GameContext(_alice, new[] { _alice, _bob }, _alice, 1, StepStateType.PreCombatMain, _stack);

        var bobLifeBefore = _bob.LifeTotal;

        await _flow.CastAsync(
            _alice, vs,
            VaporSnagFactory.BuildDefinition(),
            agent, ctx,
            alternativeCost: null);

        _resolver.ResolveTop(_stack);

        // Bear is in Bob's hand.
        bear.Zone.Should().Be(ZoneType.Hand);
        _bob.Zones.Hand.GetCards().Should().Contain(bear);
        _bob.Zones.Battlefield.GetCards().Should().NotContain(bear);

        // Bob (the controller of the creature) loses 1 life.
        _bob.LifeTotal.Should().Be(bobLifeBefore - 1,
            because: "Vapor Snag's second clause: 'its controller loses 1 life'");

        // Alice's life is unchanged.
        _alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task VaporSnag_TargetLeavesBeforeResolution_NoOpNoBounceNoLifeLoss()
    {
        // Bob had a creature on the battlefield, but it has already left
        // (zone changed to Graveyard) by the time Vapor Snag resolves.
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2)
        { Owner = _bob, Controller = _bob };
        // Do NOT put the bear on the battlefield — it's already gone.
        bear.SetZone(ZoneType.Graveyard);
        _bob.Zones.Graveyard.AddCard(bear);

        var vs = VaporSnagFactory.Create(_alice);
        vs.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(vs);

        var agent = new ScriptedAgent();
        agent.QueueTargets(new[] { (object)bear });
        agent.QueueMana(PaymentAnswer.Proposed);
        var ctx = new GameContext(_alice, new[] { _alice, _bob }, _alice, 1, StepStateType.PreCombatMain, _stack);

        var bobLifeBefore = _bob.LifeTotal;

        // CR 601.2c: the target is already illegal when the spell is cast, so
        // the cast is reversed and nothing happens to the target (#3667).
        var cast = () => _flow.CastAsync(
            _alice, vs,
            VaporSnagFactory.BuildDefinition(),
            agent, ctx,
            alternativeCost: null);
        await cast.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not a legal target*");

        // CR 601.2c — the target is not on the battlefield; the cast is reversed.
        bear.Zone.Should().Be(ZoneType.Graveyard,
            because: "illegal target at resolution: bear is not on the battlefield");
        _bob.Zones.Hand.GetCards().Should().NotContain(bear);
        _bob.LifeTotal.Should().Be(bobLifeBefore,
            because: "no life loss when the target fizzles (CR 608.2b)");
    }

}
