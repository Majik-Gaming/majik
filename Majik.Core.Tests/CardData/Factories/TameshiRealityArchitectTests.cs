using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tests.Helpers;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="TameshiRealityArchitectFactory"/>
/// (Kamigawa: Neon Dynasty, {2}{U}). Legendary Creature — Moonfolk Wizard 2/3.
///
/// Covers BOTH abilities:
///   - the once-each-turn noncreature-bounce draw trigger ("Whenever one or
///     more noncreature permanents are returned to hand, draw a card. This
///     ability triggers only once each turn.");
///   - the "{X}{W}, Return a land you control to hand: Return target
///     artifact/enchantment card with mv ≤ X from your graveyard to the
///     battlefield. Activate only as a sorcery." reanimation, now FULL via the
///     GAP 2 per-activation X ledger (chosen X read off
///     <see cref="Abilities.ResolutionContext.ChosenX"/>).
/// </summary>
public class TameshiRealityArchitectTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    private static void Seed(Player p, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var c = new Sorcery($"Lib {p.Name} {i}", "{1}");
            c.SetOwner(p);
            p.Zones.Library.AddCard(c);
        }
    }

    private const int LibrarySize = 5;

    private static TestSeat Seat() => new(Deck: Enumerable.Repeat("Wastes", LibrarySize).ToArray());

    private static int Drawn(Player player) => LibrarySize - player.Zones.Library.GetCards().Count();

    /// <summary>A game on Alice's turn with Tameshi on her battlefield.</summary>
    private static (TestGame Game, Creature Tameshi) Table()
    {
        var game = new TestGame(alice: Seat(), bob: Seat());
        var tameshi = (Creature)game.Place(game.Alice, "Tameshi, Reality Architect");
        game.SetTurn(game.Alice);
        return (game, tameshi);
    }

    private static async Task Move(TestGame game, ICard card, ZoneType to)
    {
        game.Leave((Permanent)card, to);
        await game.ResolveAsync();
    }

    [Fact]
    public void Tameshi_Identity()
    {
        var c = TameshiRealityArchitectFactory.Create(_alice);

        c.Name.Should().Be("Tameshi, Reality Architect");
        c.ManaCost.Should().Be("{2}{U}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        c.Subtypes.Should().Contain(CardSubtype.Moonfolk);
        c.Subtypes.Should().Contain(CardSubtype.Wizard);
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(3);
        c.Owner.Should().BeSameAs(_alice);

        c.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1,
            "the noncreature-bounce draw trigger is the one triggered ability");
    }

    [Fact]
    public void Tameshi_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Tameshi, Reality Architect", _alice);

        c.Should().BeOfType<Creature>();
        c.Name.Should().Be("Tameshi, Reality Architect");
    }

    [Fact]
    public async Task Tameshi_NoncreatureReturnedToHand_DrawsOne()
    {
        var (game, _) = Table();
        using var _game = game;
        var artifact = game.Place(game.Alice, "Mishra's Bauble");

        await Move(game, artifact, ZoneType.Hand);

        Drawn(game.Alice).Should().Be(1, "a noncreature permanent returned to hand draws a card");
    }

    [Fact]
    public async Task Tameshi_TwoNoncreaturesSameTurn_DrawsOnlyOnce()
    {
        var (game, _) = Table();
        using var _game = game;
        var first = game.Place(game.Alice, "Mishra's Bauble");
        var second = game.Place(game.Alice, "Mishra's Bauble");

        await Move(game, first, ZoneType.Hand);
        game.Leave((Permanent)second, ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        game.Services.Stack.GetAll().Should().BeEmpty("the ability triggers only once each turn");
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(1);
    }

    [Fact]
    public async Task Tameshi_CreatureReturnedToHand_DoesNotFire()
    {
        var (game, _) = Table();
        using var _game = game;
        var bear = game.Place(game.Alice, "Grizzly Bears");

        await Move(game, bear, ZoneType.Hand);

        Drawn(game.Alice).Should().Be(0, "a creature is not a noncreature permanent");
    }

    [Fact]
    public async Task Tameshi_NonHandDestination_DoesNotFire()
    {
        var (game, _) = Table();
        using var _game = game;
        var artifact = game.Place(game.Alice, "Mishra's Bauble");

        await Move(game, artifact, ZoneType.Graveyard);

        Drawn(game.Alice).Should().Be(0, "put into a graveyard is not \"returned to hand\"");
    }

    [Fact]
    public async Task Tameshi_TriggerReArmsNextTurn()
    {
        var (game, _) = Table();
        using var _game = game;
        var first = game.Place(game.Alice, "Mishra's Bauble");
        var second = game.Place(game.Alice, "Mishra's Bauble");

        await Move(game, first, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 2);
        await Move(game, second, ZoneType.Hand);

        Drawn(game.Alice).Should().Be(2, "one draw in each of two turns");
    }

    // -----------------------------------------------------------------------
    // GAP 2 — "{X}{W}, Return a land you control to its owner's hand: Return
    // target artifact or enchantment card with mana value X or less from your
    // graveyard to the battlefield. Activate only as a sorcery." (NOW emitted.)
    // -----------------------------------------------------------------------

    private static Land MakeLand(Player owner)
    {
        var l = NamedCardFactory.Create("Plains", owner);
        owner.Zones.Battlefield.AddCard(l);
        l.SetZone(ZoneType.Battlefield);
        return (Land)l;
    }

    private static Artifact MakeGyArtifact(Player owner, string cost)
    {
        var a = new Artifact("Relic", cost);
        a.SetOwner(owner);
        a.SetController(owner);
        owner.Zones.Graveyard.AddCard(a);
        a.SetZone(ZoneType.Graveyard);
        return a;
    }

    private static ActivatedAbility ReanimateAbility(Creature tameshi) =>
        tameshi.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.OfType<ManaCostCost>().Any(m => m.Cost.HasX));

    [Fact]
    public void Tameshi_HasReanimationAbility_XW_ReturnLand_SorcerySpeed()
    {
        var c = TameshiRealityArchitectFactory.Create(_alice);

        var reanimate = ReanimateAbility(c);
        reanimate.IsSorcerySpeed.Should().BeTrue("\"Activate only as a sorcery\" (CR 117.1a)");
        reanimate.Costs.OfType<ManaCostCost>().Single().Cost.HasX.Should().BeTrue(
            "the cost is {X}{W} — variable X");
        reanimate.Costs.OfType<ManaCostCost>().Single().Cost.White.Should().Be(1,
            "the cost has a {W} pip");
        reanimate.Costs.OfType<ReturnPermanentYouControlCost>().Should().ContainSingle(
            "the additional cost returns a land you control to hand");
        reanimate.TargetRequests.Should().HaveCount(1,
            "the ability targets one artifact/enchantment card in the graveyard");
    }

    [Fact]
    public async Task Tameshi_Reanimate_X3_ReturnsMv3Artifact_AndBounceTriggerFires()
    {
        var (game, tameshi) = Table();
        using var _game = game;
        var alice = game.Alice;
        var land = game.Place(alice, "Plains");
        var relic = game.Place(alice, "Chromatic Lantern", ZoneType.Graveyard); // mana value 3
        game.AddMana(alice, "3W");
        game.Script(alice).QueueX(3);

        (await game.ActivateAsync(alice, ReanimateAbility(tameshi), relic)).Should().BeTrue();
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Hand, "the land was returned to hand by the cost");
        relic.Zone.Should().Be(ZoneType.Battlefield, "X = 3 reaches mana value 3");
        alice.Zones.Battlefield.GetCards().Should().Contain(relic);
        Drawn(alice).Should().Be(1, "a land is a noncreature permanent returned to hand");
    }

    [Fact]
    public void Tameshi_Reanimate_Mv4_IsIllegal_AtX3()
    {
        ZoneServiceRegistry.Clear();
        try
        {
            var bus = new EventBus();
            var zones = new ZoneService(bus);
            ZoneServiceRegistry.Set(_alice, zones);

            var tameshi = TameshiRealityArchitectFactory.Create(_alice);
            _alice.Zones.Battlefield.AddCard(tameshi);
            tameshi.SetZone(ZoneType.Battlefield);

            var bigRelic = MakeGyArtifact(_alice, "{4}"); // mv 4 — illegal at X=3.

            var reanimate = ReanimateAbility(tameshi);
            reanimate = reanimate.WithAnnouncedX(3);
            reanimate.SetChosenTargets(new[] { new object[] { bigRelic } });
            ContextResolve.Resolve(reanimate, _alice);

            bigRelic.Zone.Should().Be(ZoneType.Graveyard,
                "X=3 < the mv-4 artifact's cost → the reanimation fizzles (mv ≤ X gate)");
            _alice.Zones.Battlefield.GetCards().Should().NotContain(bigRelic);
        }
        finally
        {
            ZoneServiceRegistry.Clear();
        }
    }

    // -----------------------------------------------------------------------
    // tameshi-resolutioncontext-source-rebindsafe-migration — the reanimation
    // ability now reads its controller / source off the live
    // ResolutionContext (ctx.Controller / ctx.Source) instead of capturing the
    // authoring Tameshi card, and its candidate gatherer is a re-homeable
    // ControllerScopedGatherer rather than a closure that captures the
    // controller. The ability is therefore marked RebindSafe = true so Agatha's
    // Soul Cauldron's group-grant can soundly re-home it onto a counter-bearing
    // bearer (CR 707.2 / 613.1f). The "{X}" reanimation is OUTSIDE the
    // OracleActivatedAbilityBinder reconstructable set, so the RebindTo of the
    // REAL ability is the only sound re-home.
    // -----------------------------------------------------------------------

    [Fact]
    public void Tameshi_ReanimateAbility_IsRebindSafe()
    {
        var c = TameshiRealityArchitectFactory.Create(_alice);
        ReanimateAbility(c).RebindSafe.Should().BeTrue(
            "the reanimation effect + gatherer read source/controller off the live " +
            "ResolutionContext, so Agatha's group-grant can soundly re-home it");
    }

    [Fact]
    public void Tameshi_Reanimate_RebindToBearer_ReanimatesUnderBearerController()
    {
        ZoneServiceRegistry.Clear();
        try
        {
            // Tameshi authored under Alice; Agatha re-homes its reanimation
            // ability onto a Bob-controlled bearer. Resolution must read the
            // BEARER's controller (Bob) off ResolutionContext, reanimating from
            // Bob's graveyard to Bob's battlefield — never Alice's.
            var bus = new EventBus();
            var bobZones = new ZoneService(bus);
            ZoneServiceRegistry.Set(_bob, bobZones);

            var tameshi = TameshiRealityArchitectFactory.Create(_alice);

            var bearer = new Creature("Counter Bear", "{1}{G}", 2, 2);
            bearer.SetOwner(_bob);
            bearer.ChangeController(_bob);
            _bob.Zones.Battlefield.AddCard(bearer);
            bearer.SetZone(ZoneType.Battlefield);

            // A mv-2 relic in BOB's graveyard (the bearer-controller's).
            var bobRelic = new Artifact("Bob Relic", "{2}");
            bobRelic.SetOwner(_bob);
            bobRelic.SetController(_bob);
            _bob.Zones.Graveyard.AddCard(bobRelic);
            bobRelic.SetZone(ZoneType.Graveyard);

            var rehomed = ReanimateAbility(tameshi).RebindTo(bearer, _bob);
            rehomed = rehomed.WithAnnouncedX(2);
            rehomed.SetChosenTargets(new[] { new object[] { bobRelic } });
            ContextResolve.Resolve(rehomed, _bob, _bob, _alice);

            bobRelic.Zone.Should().Be(ZoneType.Battlefield,
                "the re-homed ability reanimates under the BEARER's controller (Bob)");
            _bob.Zones.Battlefield.GetCards().Should().Contain(bobRelic);
            _alice.Zones.Battlefield.GetCards().Should().NotContain(bobRelic,
                "the reanimated card enters under Bob, not the originally-authored Alice");
        }
        finally
        {
            ZoneServiceRegistry.Clear();
        }
    }

    [Fact]
    public void Tameshi_Reanimate_RebindToBearer_GathererScopesToBearerControllerGraveyard()
    {
        // The re-homed candidate gatherer enumerates the BEARER's controller's
        // graveyard artifacts/enchantments (Bob's), not the authoring Alice's.
        var tameshi = TameshiRealityArchitectFactory.Create(_alice);

        var aliceRelic = MakeGyArtifact(_alice, "{1}"); // Alice's GY.
        var bearer = new Creature("Counter Bear", "{1}{G}", 2, 2);
        bearer.SetOwner(_bob);
        bearer.ChangeController(_bob);
        var bobRelic = new Artifact("Bob Relic", "{2}");
        bobRelic.SetOwner(_bob);
        bobRelic.SetController(_bob);
        _bob.Zones.Graveyard.AddCard(bobRelic);
        bobRelic.SetZone(ZoneType.Graveyard);

        var rehomed = ReanimateAbility(tameshi).RebindTo(bearer, _bob);
        var request = rehomed.TargetRequests.Single();
        var candidates = request.CandidatesIn(ContextResolve.Game(_bob, _bob, _alice));

        candidates.Should().Contain(bobRelic, "the re-homed gatherer scopes to Bob's graveyard");
        candidates.Should().NotContain(aliceRelic,
            "the originally-authored Alice's graveyard is no longer enumerated after re-home");
    }

    [Fact]
    public void Tameshi_Reanimate_OwnSource_NoRebind_StillReanimatesUnderController()
    {
        // Regression: the own-source (un-rehomed) resolution still reanimates
        // under Tameshi's controller via ResolutionContext.Source/Controller —
        // the migration must not break the base case.
        ZoneServiceRegistry.Clear();
        try
        {
            Seed(_alice, 3);
            var bus = new EventBus();
            var zones = new ZoneService(bus);
            ZoneServiceRegistry.Set(_alice, zones);

            var tameshi = TameshiRealityArchitectFactory.Create(_alice);
            _alice.Zones.Battlefield.AddCard(tameshi);
            tameshi.SetZone(ZoneType.Battlefield);

            var relic = MakeGyArtifact(_alice, "{2}");

            var reanimate = ReanimateAbility(tameshi);
            reanimate = reanimate.WithAnnouncedX(2);
            reanimate.SetChosenTargets(new[] { new object[] { relic } });
            ContextResolve.Resolve(reanimate, _alice, _alice, _bob);

            relic.Zone.Should().Be(ZoneType.Battlefield,
                "the own-source ability reanimates under Tameshi's controller (Alice)");
            _alice.Zones.Battlefield.GetCards().Should().Contain(relic);
        }
        finally
        {
            ZoneServiceRegistry.Clear();
        }
    }
}
