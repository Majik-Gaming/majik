using Majik.Core.Tests.Helpers;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Dress Down — Enchantment {1}{U}, Flash.
///   "When this enchantment enters, draw a card. Creatures lose all abilities.
///    At the beginning of the end step, sacrifice this enchantment."
///
/// The ability removal is layer 6 (CR 613.1f) and applies to whatever is a
/// creature while Dress Down is on the battlefield (CR 611.3a). It is played in
/// a game and a game copy in <c>BusRowCardsInAGameTests</c>.
/// </summary>
public class DressDownTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;
    private IEventBus _bus => _game.Services.EventBus;
    private ContinuousEffectsService _effects => _game.Services.Effects;
    private ZoneService _zones => _game.Services.Zones;

    /// <summary>
    /// Seed a card into <paramref name="owner"/>'s library so a subsequent
    /// <see cref="ZoneService.MoveCard"/> from Library → Battlefield
    /// actually populates the player-side battlefield zone (the
    /// <see cref="ZoneManager.MoveCard"/> path only adds to target if
    /// source removal succeeded).
    /// </summary>
    private void StartInLibrary(ICard card, Player owner)
    {
        card.SetOwner(owner);
        _game.Place(owner, card, ZoneType.Library);
    }

    // ------------------------------------------------------------------
    // Card identity + dispatch + Flash
    // ------------------------------------------------------------------

    [Fact]
    public void DressDown_IsEnchantmentNamedDressDown_AtCost1U()
    {
        var dd = (Enchantment)_game.Game.CreateCard(_alice, "Dress Down");

        dd.Name.Should().Be("Dress Down");
        dd.HasType(CardType.Enchantment).Should().BeTrue();
        dd.ManaCost.Should().Be("{1}{U}");
        dd.Owner.Should().BeSameAs(_alice);
        dd.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_DressDown_WithFlash()
    {
        var dd = NamedCardFactory.Create("Dress Down", _alice);

        dd.Should().BeOfType<Enchantment>();
        dd.Name.Should().Be("Dress Down");
        dd.ManaCost.Should().Be("{1}{U}");

        // CR 702.8 — Flash keyword wired on the shape-only dispatch.
        dd.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Flash",
                "Dress Down has Flash (CR 702.8)");
    }

    // ------------------------------------------------------------------
    // CR 613.1f — layer 6
    // ------------------------------------------------------------------

    private Creature Hasty()
    {
        var guide = new Creature("Goblin Guide", "{R}", 2, 2,
            subtypes: new[] { CardSubtype.Goblin })
        {
            ActiveEffects = _effects,
        };
        guide.SetController(_alice);
        guide.AddAbility(new KeywordAbility("Haste", guide, _alice));
        StartInLibrary(guide, _alice);
        return guide;
    }

    private Enchantment DressDownEnters()
    {
        var dd = (Enchantment)_game.Game.CreateCard(_alice, "Dress Down");
        StartInLibrary(dd, _alice);
        _zones.MoveCard(dd, ZoneType.Library, ZoneType.Battlefield, _alice);
        return dd;
    }

    [Fact]
    public void DressDown_StripsKeywords_FromCreaturesAlreadyThereAndEnteringLater()
    {
        var there = Hasty();
        var later = Hasty();
        _zones.MoveCard(there, ZoneType.Library, ZoneType.Battlefield, _alice);
        _effects.Compute(there).Keywords.Should().Contain("Haste");

        DressDownEnters();
        _zones.MoveCard(later, ZoneType.Library, ZoneType.Battlefield, _alice);

        foreach (var creature in new[] { there, later })
        {
            var under = _effects.Compute(creature);
            under.Keywords.Should().NotContain("Haste", "it loses all abilities");
            (under.Power, under.Toughness).Should().Be((2, 2), "Dress Down sets no power or toughness");
        }
    }

    /// <summary>Tarmogoyf's characteristic-defining ability is gone before layer 7a
    /// (CR 613.1f, 613.4a), so nothing defines its <c>*</c> (CR 208.2a).</summary>
    [Fact]
    public void DressDown_TarmogoyfLosesItsDefiningAbility()
    {
        var goyf = ((Creature)_game.Game.CreateCard(_alice, "Tarmogoyf")).InGame(_effects, _alice, _bob);
        goyf.ActiveEffects = _effects;
        StartInLibrary(goyf, _alice);
        _zones.MoveCard(goyf, ZoneType.Library, ZoneType.Battlefield, _alice);

        _game.Place(_alice, new Card("Spell", "", cardTypes: new[] { CardType.Instant }), ZoneType.Graveyard);
        _game.Place(_alice, new Card("Some Creature", "", cardTypes: new[] { CardType.Creature }), ZoneType.Graveyard);
        var baseline = _effects.Compute(goyf);
        (baseline.Power, baseline.Toughness).Should().Be((2, 3));

        DressDownEnters();

        var under = _effects.Compute(goyf);
        (under.Power, under.Toughness).Should().Be((0, 1));
    }

    [Fact]
    public void DressDown_LeavingTheBattlefield_RestoresAbilities()
    {
        var guide = Hasty();
        _zones.MoveCard(guide, ZoneType.Library, ZoneType.Battlefield, _alice);
        var dd = DressDownEnters();
        _effects.Compute(guide).Keywords.Should().NotContain("Haste");

        _zones.MoveCard(dd, ZoneType.Battlefield, ZoneType.Graveyard);

        _effects.Compute(guide).Keywords.Should().Contain("Haste");
    }

    // ------------------------------------------------------------------
    // CR 500.4 / CR 603.1 — end-step sacrifice trigger
    // ------------------------------------------------------------------

    /// <summary>
    /// On the controller's End step, the registered end-step trigger
    /// fires. PutPendingTriggersOnStack + resolve moves Dress Down to its
    /// owner's graveyard.
    /// </summary>
    [Fact]
    public void DressDown_AtControllersEndStep_SacrificesItself()
    {
        var stack = _game.Services.Stack;
        var triggers = _game.Services.Triggers;

        var dd = (Enchantment)_game.Game.CreateCard(_alice, "Dress Down");
        StartInLibrary(dd, _alice);
        _zones.MoveCard(dd, ZoneType.Library, ZoneType.Battlefield, _alice);

        // ETB cantrip fires on entry — drain it so this test isolates the
        // end-step sacrifice trigger.
        triggers.PutPendingTriggersOnStack(_alice);
        while (stack.Count > 0) stack.Pop()!.Resolve();

        // Fire End step on the controller's turn — the trigger should
        // queue, resolve to a sacrifice (Battlefield → Graveyard).
        _bus.Publish(new StepStartedEvent(StepStateType.End, _alice));

        triggers.PendingCount.Should().Be(1,
            "Dress Down's end-step trigger fires at the start of the controller's End step");

        triggers.PutPendingTriggersOnStack(_alice);
        stack.Count.Should().Be(1);
        stack.Pop()!.Resolve();

        dd.Zone.Should().Be(ZoneType.Graveyard,
            "the end-step trigger resolves by sacrificing Dress Down");
        _alice.Zones.Graveyard.GetCards().Should().Contain(dd);
        _alice.Zones.Battlefield.GetCards().Should().NotContain(dd);
    }

    // ------------------------------------------------------------------
    // ETB cantrip — "When this enchantment enters, draw a card." This is
    // the missing-effect the Layer-B audit surfaced (only the end-step
    // sacrifice + lose-abilities static were previously bound).
    // ------------------------------------------------------------------

    [Fact]
    public void DressDown_OnEnter_DrawsACard()
    {
        var stack = _game.Services.Stack;
        var triggers = _game.Services.Triggers;

        var dd = (Enchantment)_game.Game.CreateCard(_alice, "Dress Down");
        StartInLibrary(dd, _alice);

        // A separate card on top of the library so the draw is observable.
        var libTop = new Creature("Llanowar Elves", "{G}", 1, 1);
        libTop.SetOwner(_alice);
        _game.Place(_alice, libTop, ZoneType.Library);

        // ETB via ZoneService so the self-ETB trigger fires.
        _zones.MoveCard(dd, ZoneType.Library, ZoneType.Battlefield, _alice);

        triggers.PendingCount.Should().Be(1,
            "Dress Down's 'when this enchantment enters, draw a card' trigger fires on ETB");

        triggers.PutPendingTriggersOnStack(_alice);
        stack.Pop()!.Resolve();

        _alice.Zones.Hand.GetCards().Should().Contain(libTop,
            "the ETB cantrip drew the top of the controller's library");
    }

    /// <summary>"The end step" is every player's; no other step fires the trigger.</summary>
    [Fact]
    public void DressDown_EndStepTrigger_FiresOnAnyPlayersEndStep_AndOnNoOtherStep()
    {
        var stack = _game.Services.Stack;
        var triggers = _game.Services.Triggers;

        var dd = (Enchantment)_game.Game.CreateCard(_alice, "Dress Down");
        StartInLibrary(dd, _alice);
        _zones.MoveCard(dd, ZoneType.Library, ZoneType.Battlefield, _alice);

        // Drain the ETB cantrip trigger that fires on entry so this test
        // isolates the end-step path.
        triggers.PutPendingTriggersOnStack(_alice);
        while (stack.Count > 0) stack.Pop()!.Resolve();

        _bus.Publish(new StepStartedEvent(StepStateType.Upkeep, _alice));
        _bus.Publish(new StepStartedEvent(StepStateType.PreCombatMain, _alice));
        _bus.Publish(new StepStartedEvent(StepStateType.Cleanup, _alice));
        triggers.PendingCount.Should().Be(0, "none of these is the end step");

        _bus.Publish(new StepStartedEvent(StepStateType.End, _bob));
        triggers.PendingCount.Should().Be(1, "an opponent's end step is an end step");
    }
}
