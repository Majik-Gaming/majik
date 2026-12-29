using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for <c>Big Game Hunter</c> — Creature — Human Rebel
/// Assassin {1}{B}{B} 1/1 with an ETB "destroy target creature with power 4 or
/// greater. It can't be regenerated." trigger.
///
/// Madness {B} (CR 702.35) is intrinsic (the printed madness line + Fx.DiscardCard) and
/// is exercised by the discard funnel and card line games.
///
/// Covers:
///   - Card identity (name, cost, type, subtypes, P/T, owner / controller).
///   - ETB destroy-trigger shape (1..1 "power 4 or greater").
///   - Candidate gatherer includes power-4+, excludes power-3-or-less.
///   - Resolve: power-4+ creature → destroyed.
///   - Resolve: power-3 creature picked (illegal) → clean no-op.
///   - Resolve: target left battlefield → clean no-op.
///   - Resolve: no chosen target → clean no-op.
///   - Full cast path: ETB destroy fires on enter and resolves.
/// </summary>
[Trait("Color", "B")]
public class BigGameHunterFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private static TriggeredAbility GetEtb(Creature c) =>
        c.Abilities.OfType<TriggeredAbility>().Single(t => t.TargetRequests.Count > 0);

    private Creature CreatureOn(Player p, string name, int power, int toughness, string cost = "{4}{G}")
    {
        var c = new Creature(name, cost, power, toughness);
        c.SetOwner(p);
        c.SetController(p);
        _game.Place(p, c);
        return c;
    }

    // ── Shape ───────────────────────────────────────────────────────────────

    [Fact]
    public void BigGameHunter_IsHumanRebelAssassin_At1BB_OneOne()
    {
        var c = (Creature)_game.Game.CreateCard(_alice, "Big Game Hunter");

        c.Name.Should().Be("Big Game Hunter");
        c.ManaCost.Should().Be("{1}{B}{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Human).Should().BeTrue();
        c.HasSubtype(CardSubtype.Rebel).Should().BeTrue();
        c.HasSubtype(CardSubtype.Assassin).Should().BeTrue();
        c.BasePower.Should().Be(1);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);

        // Exactly one triggered ability: the ETB destroy.
        c.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void BigGameHunter_Etb_HasPower4OrGreaterTargetRequest()
    {
        var c = (Creature)_game.Game.CreateCard(_alice, "Big Game Hunter");
        var etb = GetEtb(c);

        etb.TargetRequests.Should().ContainSingle();
        var req = etb.TargetRequests[0];
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        req.Description.Should().Contain("power 4 or greater");
        etb.ActiveZones.Should().Contain(ZoneType.Battlefield);
    }

    // ── Candidate gatherer ──────────────────────────────────────────────────

    [Fact]
    public void BigGameHunter_Etb_CandidateGatherer_IncludesPower4Plus_ExcludesSmaller()
    {
        var bigBeast = CreatureOn(_bob, "Craw Wurm", 6, 4);
        var exactly4 = CreatureOn(_bob, "Hill Giant", 4, 3);
        var smallBear = CreatureOn(_bob, "Grizzly Bears", 2, 2, "{1}{G}");
        var three = CreatureOn(_bob, "Trained Armodon", 3, 3, "{1}{G}{G}");

        var bgh = (Creature)_game.Game.CreateCard(_alice, "Big Game Hunter");
        _game.Place(_alice, bgh);

        var etb = GetEtb(bgh);
        var ctx = new GameContext(
            _alice, new[] { _alice, _bob }, _alice, 1,
            StepStateType.PreCombatMain, _game.Services.Stack);
        var candidates = etb.TargetRequests[0].CandidatesIn(ctx);

        candidates.Should().Contain(bigBeast);
        candidates.Should().Contain(exactly4);
        candidates.Should().NotContain(smallBear);
        candidates.Should().NotContain(three);
    }

    // ── Resolve paths ───────────────────────────────────────────────────────

    [Fact]
    public async Task BigGameHunter_Etb_DestroysPower4PlusCreature()
    {
        var beast = CreatureOn(_bob, "Craw Wurm", 6, 4);
        beast.AddRegenerationShield();
        _game.Script(_alice).QueueTargets([beast]);
        _game.Enter(_alice, "Big Game Hunter");

        await _game.ResolveAsync();

        beast.Zone.Should().Be(ZoneType.Graveyard);
        _bob.Zones.Graveyard.GetCards().Should().Contain(beast);
    }

    [Fact]
    public async Task BigGameHunter_Etb_Power3CreatureIsNotATarget()
    {
        var armodon = CreatureOn(_bob, "Trained Armodon", 3, 3, "{1}{G}{G}");
        _game.Enter(_alice, "Big Game Hunter");

        await _game.ResolveAsync();

        armodon.Zone.Should().Be(ZoneType.Battlefield);
        _bob.Zones.Graveyard.GetCards().Should().NotContain(armodon);
    }

    [Fact]
    public async Task BigGameHunter_Etb_TargetLeftBattlefield_NoOp()
    {
        var beast = CreatureOn(_bob, "Craw Wurm", 6, 4);
        _game.Script(_alice).QueueTargets([beast]);
        _game.Enter(_alice, "Big Game Hunter");
        var agents = _game.Players.ToDictionary(player => player, player => (IPlayerAgent)_game.Script(player));
        await _game.Services.Triggers.PutPendingTriggersOnStackAsync(_alice, agents, _game.Context());
        _game.Services.Stack.IsEmpty.Should().BeFalse();

        _game.Leave(beast, ZoneType.Hand);
        await _game.ResolveAsync();

        beast.Zone.Should().Be(ZoneType.Hand);
        _bob.Zones.Graveyard.GetCards().Should().NotContain(beast);
    }

    [Fact]
    public async Task BigGameHunter_Etb_NoEligibleTarget_NoOp()
    {
        var hunter = _game.Enter(_alice, "Big Game Hunter");

        await _game.ResolveAsync();

        hunter.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task Cast_EtbDestroyTriggerFires_AndResolves()
    {
        var hunter = _game.Place(_alice, "Big Game Hunter", ZoneType.Hand);
        var beast = CreatureOn(_bob, "Craw Wurm", 6, 4);
        _game.AddMana(_alice, "1BB");
        _game.Script(_alice).QueueTargets([beast]);

        (await _game.CastAsync(_alice, hunter)).Should().BeTrue();
        await _game.ResolveAsync();

        hunter.Zone.Should().Be(ZoneType.Battlefield);
        beast.Zone.Should().Be(ZoneType.Graveyard);
    }
}
