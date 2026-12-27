using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// End-to-end tests for Flusterstorm (Commander 2011 / various reprints, {U}, Instant).
///
/// Oracle text (verified via Scryfall 2026-05):
///   "Counter target instant or sorcery spell unless its controller pays {1}.
///    Storm (When you cast this spell, copy it for each spell cast before it
///    this turn. You may choose new targets for the copies.)"
///
/// Covers:
///   - Card shape + dispatch by <see cref="NamedCardFactory"/>.
///   - SpellDefinition shape (single 1..1 "target instant or sorcery spell").
///   - Counter an instant whose controller has no {1} (countered → graveyard, CR 701.5).
///   - Counter a sorcery whose controller has no {1}.
///   - Auto-pay path: controller has {1} → spell resolves uncountered (CR 118.4).
///   - Type filter: target is a creature spell (CR 608.2b) → no-op.
///   - Structural Storm trigger attached (CR 702.40).
///   - The storm copies are proved in real games (<c>StormInAGameTests</c>).
/// </summary>
[Trait("Color", "U")]
public class FlusterstormFactoryTests
{
    private readonly EventBus _bus = new();
    private readonly Majik.Core.Stack.Stack _stack;
    private readonly SpellCastFlow _flow;
    private readonly ZoneService _zones;
    private readonly StackResolver _resolver;
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    private Instant BuildCard() => (Instant)new ScryfallCardFactory(EmbeddedCardRepository.Shared).Create("Flusterstorm", _alice);

    public FlusterstormFactoryTests()
    {
        _stack = new Majik.Core.Stack.Stack(_bus);
        _zones = new ZoneService(_bus);
        _flow = new SpellCastFlow(_stack, _zones, _bus);
        _resolver = new StackResolver(_bus, _zones);
    }

    // -----------------------------------------------------------------------
    // Card identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void Create_HasInstantShape_Blue_AtCostU()
    {
        var fs = BuildCard();

        fs.Name.Should().Be("Flusterstorm");
        fs.ManaCostValue.ToBraceString().Should().Be("{U}");
        fs.HasType(CardType.Instant).Should().BeTrue();
        CardColors.GetColors(fs).Should().Contain(ManaColor.Blue);
        fs.ManaCostValue.TotalValue.Should().Be(1);
        fs.Owner.Should().BeSameAs(_alice);
        fs.Controller.Should().BeNull("CR 109.4 gives the instant a controller while it is a spell");
    }
    [Fact]
    public void SpellDefinition_DeclaresSingleTargetInstantOrSorcerySpellRequest()
    {
        var def = FlusterstormFactory.BuildDefinition(o => o, null);

        def.Modes.Should().BeEmpty();
        def.HasVariableX.Should().BeFalse();
        def.TargetRequests.Should().HaveCount(1);
        def.TargetRequests[0].MinTargets.Should().Be(1);
        def.TargetRequests[0].MaxTargets.Should().Be(1);
        def.TargetRequests[0].Description.Should().Contain("instant or sorcery");
    }

    // -----------------------------------------------------------------------
    // Structural Storm trigger
    // -----------------------------------------------------------------------

    [Fact]
    public void Card_HasStructuralStormTrigger()
    {
        var fs = BuildCard();

        var triggers = fs.Abilities.OfType<TriggeredAbility>().ToList();
        triggers.Should().HaveCount(1, "Flusterstorm prints one triggered ability — Storm.");

        var storm = triggers[0];
        storm.Source.Should().BeSameAs(fs);
        storm.Controller.Should().BeSameAs(_alice);
        storm.ActiveZones.Should().Contain(ZoneType.Stack,
            "Storm functions on the stack (CR 702.40a).");
        storm.Condition.EventType.Should().Be(typeof(SpellCastEvent));
    }

    // -----------------------------------------------------------------------
    // Counter when controller can't pay {1}
    // -----------------------------------------------------------------------

    [Fact]
    public async Task CountersInstantSpell_WhenControllerCannotPayOne()
    {
        var fs = BuildCard();
        fs.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(fs);

        var bobBolt = new Instant("Lightning Bolt", "{R}") { Owner = _bob, Controller = _bob };
        var bobSpell = new Majik.Core.Spells.Spell(bobBolt, _bob);
        _stack.Push(bobSpell);

        var agent = new ScriptedAgent();
        agent.QueueTargets(new[] { (object)bobSpell });
        agent.QueueMana(PaymentAnswer.Proposed);
        var ctx = new GameContext(_alice, new[] { _alice, _bob }, _alice, 1, StepStateType.PreCombatMain, _stack);

        await _flow.CastAsync(
            _alice, fs,
            FlusterstormFactory.BuildDefinition(o => o, _stack),
            agent, ctx,
            alternativeCost: null);

        _stack.Top!.Controller.Should().BeSameAs(_alice);
        _resolver.ResolveTop(_stack);

        bobBolt.Zone.Should().Be(ZoneType.Graveyard,
            because: "Bob has no {1}; the unless-pay rider fails and Flusterstorm counters (CR 701.5)");
    }

    [Fact]
    public async Task CountersSorcerySpell_WhenControllerCannotPayOne()
    {
        var fs = BuildCard();
        fs.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(fs);

        var bobSorc = new Sorcery("Demonic Tutor", "{1}{B}") { Owner = _bob, Controller = _bob };
        var bobSpell = new Majik.Core.Spells.Spell(bobSorc, _bob);
        _stack.Push(bobSpell);

        var agent = new ScriptedAgent();
        agent.QueueTargets(new[] { (object)bobSpell });
        agent.QueueMana(PaymentAnswer.Proposed);
        var ctx = new GameContext(_alice, new[] { _alice, _bob }, _alice, 1, StepStateType.PreCombatMain, _stack);

        await _flow.CastAsync(
            _alice, fs,
            FlusterstormFactory.BuildDefinition(o => o, _stack),
            agent, ctx,
            alternativeCost: null);

        _resolver.ResolveTop(_stack);

        bobSorc.Zone.Should().Be(ZoneType.Graveyard,
            because: "Flusterstorm counters sorcery spells too");
    }

    // -----------------------------------------------------------------------
    // Auto-pay path: controller has {1} → no-op
    // -----------------------------------------------------------------------

    [Fact]
    public async Task DoesNotCounter_WhenControllerAutoPaysOne()
    {
        var fs = BuildCard();
        fs.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(fs);

        var bobBolt = new Instant("Lightning Bolt", "{R}") { Owner = _bob, Controller = _bob };
        var bobSpell = new Majik.Core.Spells.Spell(bobBolt, _bob);
        _stack.Push(bobSpell);

        _bob.AddManaToPool(ManaCost.Zero.AddGenericCost(1));

        var agent = new ScriptedAgent();
        agent.QueueTargets(new[] { (object)bobSpell });
        agent.QueueMana(PaymentAnswer.Proposed);
        var ctx = new GameContext(_alice, new[] { _alice, _bob }, _alice, 1, StepStateType.PreCombatMain, _stack);

        await _flow.CastAsync(
            _alice, fs,
            FlusterstormFactory.BuildDefinition(o => o, _stack),
            agent, ctx,
            alternativeCost: null);

        _resolver.ResolveTop(_stack);

        bobBolt.Zone.Should().NotBe(ZoneType.Graveyard,
            because: "Bob paid {1}; the counter no-ops and Bolt remains uncountered");
    }

    // -----------------------------------------------------------------------
    // Type filter — creature spell is illegal target at resolve
    // -----------------------------------------------------------------------

    [Fact]
    public async Task DoesNotCounter_CreatureSpell()
    {
        var fs = BuildCard();
        fs.SetZone(ZoneType.Hand);
        _alice.Zones.Hand.AddCard(fs);

        var bobBear = new Creature("Grizzly Bears", "{1}{G}", 2, 2) { Owner = _bob, Controller = _bob };
        var bobSpell = new Majik.Core.Spells.Spell(bobBear, _bob);
        _stack.Push(bobSpell);

        var agent = new ScriptedAgent();
        agent.QueueTargets(new[] { (object)bobSpell });
        agent.QueueMana(PaymentAnswer.Proposed);
        var ctx = new GameContext(_alice, new[] { _alice, _bob }, _alice, 1, StepStateType.PreCombatMain, _stack);

        // CR 601.2c: the target is already illegal when the spell is cast, so
        // the cast is reversed and nothing happens to the target (#3667).
        var cast = () => _flow.CastAsync(
            _alice, fs,
            FlusterstormFactory.BuildDefinition(o => o, _stack),
            agent, ctx,
            alternativeCost: null);
        await cast.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not a legal target*");

        bobBear.Zone.Should().NotBe(ZoneType.Graveyard,
            because: "Flusterstorm does not counter creature spells (CR 608.2b)");
    }
}
