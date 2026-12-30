using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tests.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Payments;

namespace Majik.Core.Tests.Keywords;

/// <summary>
/// Tests for the Offspring keyword subsystem (CR 702.175) — the optional
/// additional cast cost (<see cref="OffspringAdditionalCost"/>, CR 702.175a)
/// plus the resolving permanent's ETB token-copy trigger
/// (<see cref="OffspringAbility"/>, CR 702.175a — "create a 1/1 token copy of
/// it"). Driven through Manifold Mouse + Pawpatch Recruit (Bloomburrow).
/// </summary>
public class OffspringTests
{
    private readonly TestGame _game = new();
    private Majik.Core.Events.IEventBus _bus => _game.Services.EventBus;
    private Majik.Core.Stack.Stack _stack => _game.Services.Stack;
    private readonly SpellCastFlow _flow;
    private ZoneService _zones => _game.Services.Zones;
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    public OffspringTests()
    {
        _flow = new SpellCastFlow(_stack, _zones, _bus);
    }

    // -----------------------------------------------------------------------
    // OffspringAdditionalCost (CR 702.175a) — the optional cast-time payment
    // -----------------------------------------------------------------------

    [Fact]
    public void OffspringCost_Pay_DrainsMana_AndStampsSentinel()
    {
        var mouse = ManifoldMouseFactory.Create(_alice);
        _alice.AddManaToPool(mouse.ManaCostValue);
        _alice.AddManaToPool(ManaCost.Parse("{2}"));

        var cost = ManifoldMouseFactory.BuildOffspringCost(mouse);
        TestPayments.PayCast(_alice, mouse, cost).Paid.Should().BeTrue();

        mouse.WasOffspringPaid.Should().BeTrue("CR 702.175a — paying stamps the sentinel");
        _alice.ManaPool.IsEmpty.Should().BeTrue("CR 601.2f: the printed cost and the {2} additional cost, one total");
    }

    [Fact]
    public void OffspringCost_CannotPay_WhenShortMana()
    {
        var mouse = ManifoldMouseFactory.Create(_alice);
        _alice.AddManaToPool(mouse.ManaCostValue);
        _alice.AddManaToPool(ManaCost.Parse("{1}")); // only 1, needs 2
        var floating = _alice.ManaPool.Total;

        var cost = ManifoldMouseFactory.BuildOffspringCost(mouse);
        TestPayments.CanPayCast(_alice, mouse, cost).Should().BeFalse();
        TestPayments.PayCast(_alice, mouse, cost).Paid.Should().BeFalse();

        mouse.WasOffspringPaid.Should().BeFalse();
        _alice.ManaPool.Total.Should().Be(floating, "no partial payment: pool untouched (CR 601.2h)");
    }

    [Fact]
    public void OffspringPaymentBelongsToTheSpellObject()
    {
        var mouse = _game.Place(_alice, ManifoldMouseFactory.Create(_alice), ZoneType.Stack);
        mouse.WasOffspringPaid.Should().BeFalse();
        _game.AddMana(_alice, "3R");
        TestPayments.PayCast(_alice, mouse, ManifoldMouseFactory.BuildOffspringCost(mouse)).Paid.Should().BeTrue();
        mouse.WasOffspringPaid.Should().BeTrue();
        _zones.MoveCard(mouse, ZoneType.Stack, ZoneType.Graveyard);
        mouse.WasOffspringPaid.Should().BeFalse("CR 400.7 — the next object starts with its own cast information");
    }

    // -----------------------------------------------------------------------
    // OffspringAbility ETB (CR 702.175a) — create a 1/1 token copy
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Etb_OffspringPaid_CreatesOneOneTokenCopy()
    {
        var triggers = _game.Services.Triggers;
        var mouse = ManifoldMouseFactory.Create(_alice, triggers);
        _game.PushSpell(_alice, mouse);
        _game.AddMana(_alice, "3R");
        TestPayments.PayCast(_alice, mouse, ManifoldMouseFactory.BuildOffspringCost(mouse)).Paid.Should().BeTrue();
        await _game.ResolveAsync();

        var tokens = _alice.Zones.Battlefield.GetCards()
            .OfType<Creature>()
            .Where(c => c.IsToken)
            .ToList();

        tokens.Should().HaveCount(1, "CR 702.175a — Offspring paid mints one token copy");
        var token = tokens[0];
        token.Name.Should().Be("Manifold Mouse", "the token is a copy — same name");
        token.BasePower.Should().Be(1, "CR 702.175a — except it's 1/1");
        token.BaseToughness.Should().Be(1, "CR 702.175a — except it's 1/1");
        token.GetEffectiveSubtypes().Should().Contain(CardSubtype.Mouse, "copies subtypes");
        token.Controller.Should().BeSameAs(_alice);

        mouse.WasOffspringPaid.Should().BeTrue("each trigger of this object reads the same cast payment");
    }

    [Fact]
    public void Etb_OffspringNotPaid_CreatesNoToken()
    {
        var triggers = _game.Services.Triggers;
        var mouse = ManifoldMouseFactory.Create(_alice, triggers);
        EnterBattlefield(mouse);
        triggers.PendingCount.Should().Be(0, "CR 603.4: a permanent entering from hand has no Offspring payment");

        _alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Count(c => c.IsToken)
            .Should().Be(0, "CR 702.175a — no token when Offspring wasn't paid");
    }

    [Fact]
    public async Task Etb_TokenCopy_CopiesKeywords_AndForcesOneOne_OnPawpatch()
    {
        var triggers = _game.Services.Triggers;
        var rabbit = PawpatchRecruitFactory.Create(_alice, triggers);
        _game.PushSpell(_alice, rabbit);
        _game.AddMana(_alice, "2G");
        TestPayments.PayCast(_alice, rabbit, PawpatchRecruitFactory.BuildOffspringCost(rabbit)).Paid.Should().BeTrue();
        await _game.ResolveAsync();

        var token = _alice.Zones.Battlefield.GetCards()
            .OfType<Creature>().Single(c => c.IsToken);

        token.Name.Should().Be("Pawpatch Recruit");
        token.BasePower.Should().Be(1, "Pawpatch is a printed 2/1 but the copy is 1/1");
        token.BaseToughness.Should().Be(1);
        token.Abilities.OfType<KeywordAbility>()
            .Select(k => k.Keyword)
            .Should().Contain("Trample", "the copy keeps the source's keyword abilities");
        token.GetEffectiveSubtypes().Should().Contain(CardSubtype.Rabbit);
    }

    // -----------------------------------------------------------------------
    // Full cast pipeline through SpellCastFlow (CR 601.2 → 702.175)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Cast_WithOffspring_SurvivesResolution_ThenEtbMintsCopy()
    {
        var triggers = _game.Services.Triggers;
        var mouse = ManifoldMouseFactory.Create(_alice, triggers);
        _game.Place(_alice, mouse, ZoneType.Hand);
        await CastPermanent(mouse, ManifoldMouseFactory.BuildOffspringCost(mouse));
        mouse.WasOffspringPaid.Should().BeTrue();

        await _game.ResolveAsync();

        _alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Count(c => c.IsToken)
            .Should().Be(1, "the 1/1 token copy is minted on the post-resolution ETB");
        mouse.WasOffspringPaid.Should().BeTrue("every trigger of this entry sees the same paid cost");
    }

    [Fact]
    public async Task Cast_WithoutOffspring_NoToken()
    {
        var triggers = _game.Services.Triggers;
        var mouse = ManifoldMouseFactory.Create(_alice, triggers);
        _game.Place(_alice, mouse, ZoneType.Hand);

        await CastPermanent(mouse, chosen: null);

        mouse.WasOffspringPaid.Should().BeFalse();

        await _game.Services.Resolver.ResolveTopAsync(_stack);
        triggers.PendingCount.Should().Be(0);

        _alice.Zones.Battlefield.GetCards().OfType<Creature>()
            .Count(c => c.IsToken)
            .Should().Be(0);
    }

    [Theory]
    [InlineData("{1}", 0, false, 0)]
    [InlineData("{2}", 1, false, 0)]
    [InlineData("{2}", 1, true, 1)]
    public async Task EntryChecksTheExactPaidInstance(string mana, int instance, bool secondInstance, int expected)
    {
        var mouse = (Creature)_game.Place(_alice, "Manifold Mouse", ZoneType.Hand);
        if (secondInstance) OffspringAbility.Attach(mouse, _game.Services.Triggers, ManifoldMouseFactory.OffspringCost, instance: 1);
        var choice = new OffspringAdditionalCost(mouse, ManaCost.Parse(mana), instance);
        await CastPermanent(mouse, choice);
        await _game.Services.Resolver.ResolveTopAsync(_stack);

        _game.Services.Triggers.PendingCount.Should().Be(expected);
        await _game.ResolveAsync();
        _alice.Zones.Battlefield.GetCards().OfType<Creature>().Count(c => c.IsToken).Should().Be(expected);
    }

    [Theory]
    [InlineData("5U", 0)]
    [InlineData("4UU", 1)]
    public async Task ColoredOffspringPaymentRequiresAndUsesThePrintedPip(string mana, int expected)
    {
        var lasher = (Creature)_game.Place(_alice, "Splash Lasher", ZoneType.Hand);
        _game.PushSpell(_alice, lasher);
        _game.AddMana(_alice, mana);
        var cost = new OffspringAdditionalCost(lasher, ManaCost.Parse("{1}{U}"));
        TestPayments.PayCast(_alice, lasher, cost).Paid.Should().Be(expected == 1);
        _game.Script(_alice).QueueTargets([]);
        if (expected == 1) _game.Script(_alice).QueueTargets([]);
        await _game.ResolveAsync();
        _alice.Zones.Battlefield.GetCards().OfType<Creature>().Count(c => c.IsToken).Should().Be(expected);
    }

    [Theory]
    [InlineData(false, false, false, 0)]
    [InlineData(false, true, false, 0)]
    [InlineData(true, false, false, 2)]
    [InlineData(true, true, false, 4)]
    [InlineData(true, false, true, 2)]
    public async Task SpellCopiesInheritTheDecisionAndOrdinaryTokensDoNot(
        bool paid, bool doubler, bool retainCast, int expectedOffspring)
    {
        if (doubler) _game.Place(_bob, "Doubling Season");
        var mouse = (Creature)_game.Place(_alice, "Manifold Mouse", ZoneType.Hand);
        var original = await CastPermanent(mouse, paid ? ManifoldMouseFactory.BuildOffspringCost(mouse) : null);
        if (retainCast) SpellCopier.RetainCast(original);
        SpellCopier.PushCopyOfTopSpell(_stack, original, _bob);
        var first = _stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(s => s.IsCopy);
        SpellCopier.PushCopyOfTopSpell(_stack, first, _bob);

        using (var fork = new GameCopy(_game))
        {
            fork.Sandbox.State.IsComplete.Should().BeTrue();
            fork.Services.Stack.Count.Should().Be(3);
            await fork.ResolveAsync();
            AssertCopiedTokens(fork.Of(_bob));
        }
        _bob.Zones.Battlefield.GetCards().OfType<Creature>().Should().BeEmpty();

        var counter = _game.Place(_bob, "Counterspell", ZoneType.Hand);
        _game.AddMana(_bob, "UU");
        (await _game.CastAsync(_bob, counter, original)).Should().BeTrue();
        await _game.ResolveAsync();
        mouse.Zone.Should().Be(ZoneType.Graveyard);
        AssertCopiedTokens(_bob);

        void AssertCopiedTokens(Player controller)
        {
            var tokens = controller.Zones.Battlefield.GetCards().OfType<Creature>().ToArray();
            tokens.Should().HaveCount(2 + expectedOffspring).And.OnlyContain(c => c.IsToken);
            tokens.Count(c => c.WasOffspringPaid).Should().Be(paid ? 2 : 0);
            tokens.Count(c => c.GetEffectiveToughness() == 1).Should().Be(expectedOffspring);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedFiringInAForkRetainsItsDepartedSource(bool stacked)
    {
        var mouse = (Creature)_game.Place(_alice, "Manifold Mouse", ZoneType.Hand);
        await CastPermanent(mouse, ManifoldMouseFactory.BuildOffspringCost(mouse));
        await _game.Services.Resolver.ResolveTopAsync(_stack);
        var original = mouse.Ref;
        _zones.MoveCard(mouse, ZoneType.Battlefield, ZoneType.Exile);
        _zones.MoveCard(mouse, ZoneType.Exile, ZoneType.Battlefield, controller: _bob);
        _game.Services.Triggers.PendingCount.Should().Be(1);
        if (stacked) _game.Services.Triggers.PutPendingTriggersOnStack(_alice);

        using var copy = new GameCopy(_game);
        copy.Sandbox.State.IsComplete.Should().BeTrue();
        copy.Of(mouse).Ref.Should().NotBe(original);
        copy.Of(mouse).WasOffspringPaid.Should().BeFalse();
        await copy.ResolveAsync();
        copy.Of(_alice).Zones.Battlefield.GetCards().OfType<Creature>()
            .Should().ContainSingle().Which.Controller.Should().BeSameAs(copy.Of(_alice));
        copy.Of(_bob).Zones.Battlefield.GetCards().Should().ContainSingle().Which.Should().BeSameAs(copy.Of(mouse));
        _alice.Zones.Battlefield.GetCards().Should().BeEmpty();
    }

    private async Task<Majik.Core.Spells.Spell> CastPermanent(Creature card, IAdditionalCost? chosen)
    {
        var definition = CastDefinitions.PlainPermanent;
        if (chosen is not null)
            definition = definition with { AdditionalCosts = [chosen] };
        // Supply the paid choice to the ordinary cast pipeline while offer and validation are tracked separately.
        _game.AddMana(_alice, "4R");
        var context = new GameContext(_alice, _game.Players, _alice, 1, StepStateType.PreCombatMain, _stack);
        return await _flow.CastAsync(_alice, card, definition, _game.Script(_alice), context,
            payment: CastPayment.InFlow(PaymentContext.For(_alice)));
    }

    // -----------------------------------------------------------------------
    // Card identity / dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void ManifoldMouse_Identity_AndDispatch()
    {
        var mouse = ManifoldMouseFactory.Create(_alice);
        mouse.HasType(CardType.Creature).Should().BeTrue();
        mouse.Name.Should().Be("Manifold Mouse");
        mouse.ManaCost.Should().Be("{1}{R}");
        mouse.BasePower.Should().Be(1);
        mouse.BaseToughness.Should().Be(2);
        mouse.Subtypes.Should().Contain(CardSubtype.Mouse).And.Contain(CardSubtype.Soldier);
        mouse.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword)
            .Should().Contain("Offspring");

        var dispatched = NamedCardFactory.Create("Manifold Mouse", _alice);
        dispatched.Should().BeOfType<Creature>();
        dispatched.Name.Should().Be("Manifold Mouse");
    }

    [Fact]
    public void PawpatchRecruit_Identity_AndDispatch()
    {
        var rabbit = PawpatchRecruitFactory.Create(_alice);
        rabbit.HasType(CardType.Creature).Should().BeTrue();
        rabbit.Name.Should().Be("Pawpatch Recruit");
        rabbit.ManaCost.Should().Be("{G}");
        rabbit.BasePower.Should().Be(2);
        rabbit.BaseToughness.Should().Be(1);
        rabbit.Subtypes.Should().Contain(CardSubtype.Rabbit).And.Contain(CardSubtype.Warrior);
        rabbit.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword)
            .Should().Contain("Offspring").And.Contain("Trample");

        var dispatched = NamedCardFactory.Create("Pawpatch Recruit", _alice);
        dispatched.Should().BeOfType<Creature>();
        dispatched.Name.Should().Be("Pawpatch Recruit");
    }

    // -----------------------------------------------------------------------
    // Manifold Mouse begin-combat grant (CR 508.1 / 702.4 / 702.19)
    // -----------------------------------------------------------------------

    [Fact]
    public async System.Threading.Tasks.Task BeginCombat_GrantsChosenKeyword_ToTargetMouse()
    {
        var triggers = _game.Services.Triggers;
        var mouse = ManifoldMouseFactory.Create(_alice, triggers);
        EnterBattlefield(mouse);

        // A second Mouse to target, wired to the layer system.
        var ally = new Creature("Ally Mouse", "{R}", 2, 2,
            subtypes: new[] { CardSubtype.Mouse }) { Owner = _alice, Controller = _alice };
        _game.Place(_alice, ally);
        ally.ActiveEffects = _game.Services.Effects;

        var combatTrigger = mouse.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.IsTriggered(new Majik.Core.Events.StepStartedEvent(
                StepStateType.BeginningOfCombat, _alice)));

        combatTrigger.SetChosenTargets(new[] { new object[] { ally } });

        // Choose Trample (index 1).
        var agent = new ScriptedAgent();
        agent.QueueMode(1);
        var ctx = new GameContext(_alice, new[] { _alice, _bob },
            _alice, 1, StepStateType.BeginningOfCombat, _stack);
        var rctx = Majik.Core.Abilities.ResolutionContext.For(_alice, agent, ctx, chosenTargets: null);

        foreach (var e in combatTrigger.Effects)
        {
            await e.ExecuteAsync(rctx);
        }

        ally.HasEffectiveKeyword("Trample").Should().BeTrue("granted Trample until end of turn");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private void EnterBattlefield(Creature c)
    {
        _game.Place(_alice, c, ZoneType.Hand);
        _zones.MoveCard(c, ZoneType.Hand, ZoneType.Battlefield, controller: _alice);
    }
}
