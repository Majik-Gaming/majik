using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #5823 (step 2 of #3696) — a copy of a game has the triggered abilities in force in it, bound to
/// the copy's objects and controllers, each once (CR 603.2, 603.6). Three seats throughout.
/// </summary>
[Trait("NotAGuard", "plays its own games; the reflection is in the inventory it compares them by")]
public sealed class TriggeredAbilitiesInACopyInAGameTests : IDisposable
{
    private readonly TestGame _game = new(
        alice: new(Deck: Enumerable.Repeat("Island", 12).ToArray()),
        bob: new(Deck: Enumerable.Repeat("Island", 12).ToArray()),
        carol: new(Deck: Enumerable.Repeat("Island", 12).ToArray()));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose() => _game.Dispose();

    private static int Power(Card creature) => ((Permanent)creature).GetEffectivePower();

    private static async Task CastAsync(GameCopy copy, Player caster, Card card, string mana, params object[] targets)
    {
        using (copy.Game.EnterScope()) StartingMana.AddManaToPool(copy.Of(caster), ManaCost.Parse(mana));
        foreach (var target in targets) copy.Script(caster).QueueTargets([target]);
        (await copy.ActAsync(caster, new PriorityAction.CastSpell(card, []))).Should().BeTrue();
        await copy.ResolveAsync();
    }

    private async Task EnterAsync(GameCopy copy, Player player, Card card)
    {
        await copy.MoveAsync(card, ZoneType.Battlefield);
        await copy.ResolveAsync();
    }

    [Fact]
    public async Task Rule702_108a_ProwessOfPermanentsAlreadyThereTriggersOnceInTheCopy()
    {
        var spear = _game.Place(Alice, "Monastery Swiftspear");
        var monk = _game.Place(Alice, "Pinnacle Monk // Mystic Peak");
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);

        await CastAsync(copy, Alice, copy.Of(bolt), "R", copy.Of(Bob));

        Power(copy.Of(spear)).Should().Be(2);
        Power(copy.Of(monk)).Should().Be(3, "prowess pumps once");
        Power(spear).Should().Be(1, "the game copied cast nothing");
        Power(monk).Should().Be(2);
    }

    [Fact]
    public async Task Rule503_1a_AnUpkeepTriggerFiresInTheCopyForItsControllerOnly()
    {
        _game.Place(Alice, "Phyrexian Arena");
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);

        await copy.RunTurnAsync(Bob, 2);
        await copy.RunTurnAsync(Carol, 3);
        copy.Of(Alice).LifeTotal.Should().Be(20, "not Alice's upkeeps");
        await copy.RunTurnAsync(Alice, 4);

        copy.Of(Alice).LifeTotal.Should().Be(19);
        copy.Of(Bob).LifeTotal.Should().Be(20);
        copy.Of(Carol).LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Rule603_6d_AGraveyardTriggerFiresFromTheCopysGraveyard()
    {
        var ghast = _game.Place(Alice, "Bloodghast", ZoneType.Graveyard);
        var bobs = _game.Place(Bob, "Island", ZoneType.Hand);
        var alices = _game.Place(Alice, "Island", ZoneType.Hand);
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueYesNo(true);

        await EnterAsync(copy, Bob, copy.Of(bobs));
        copy.Of(ghast).Zone.Should().Be(ZoneType.Graveyard, "a land of Bob's");
        await EnterAsync(copy, Alice, copy.Of(alices));

        copy.Of(ghast).Zone.Should().Be(ZoneType.Battlefield);
        ghast.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Rule603_3_ACopyTakenWhileProwessIsUnresolvedDoesNotFireAgainForTheEarlierCast()
    {
        var spear = _game.Place(Alice, "Monastery Swiftspear");
        var first = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        var second = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "R");
        (await _game.CastAsync(Alice, first, Bob)).Should().BeTrue();
        (_game.Services.Triggers.PendingCount + _game.Services.Stack.GetAll().Count).Should().BeGreaterThan(1, "prowess waits");
        using var copy = new GameCopy(_game, withStack: false);

        await CastAsync(copy, Alice, copy.Of(second), "R", copy.Of(Bob));

        // The old firing and the copy's new firing each pump once (CR 603.3, 702.108).
        Power(copy.Of(spear)).Should().Be(3);
        Power(spear).Should().Be(1);
    }

    [Fact]
    public async Task Rule702_108b_TwoPendingProwessTriggersResolveOnlyInTheFork()
    {
        var bearer = _game.Place(Alice, (Creature)DefinitionBuild.Build(
            CardDefinition.Creature("Double prowess", "R", 2, 2)
                .WithKeyword("Prowess").WithKeyword("Prowess"), Alice));
        var bauble = _game.Place(Alice, "Mishra's Bauble", ZoneType.Hand);
        _game.SetTurn(Alice);
        (await _game.CastAsync(Alice, bauble)).Should().BeTrue();
        using (_game.Game.EnterScope()) _game.Services.Triggers.PutPendingTriggersOnStack(Alice);
        var liveStack = _game.Services.Stack.GetAll().ToArray();
        liveStack.OfType<TriggeredAbility>().Should().HaveCount(2);
        var liveEffects = _game.Services.Effects.EffectCount;
        using var copy = new GameCopy(_game);

        await copy.ResolveAsync();

        copy.Services.Stack.GetAll().Should().BeEmpty();
        (copy.Of(bearer).Power, copy.Of(bearer).Toughness).Should().Be((4, 4));
        _game.Services.Stack.GetAll().Should().Equal(liveStack);
        _game.Services.Effects.EffectCount.Should().Be(liveEffects);
        (bearer.Power, bearer.Toughness).Should().Be((2, 2));
    }

    [Fact]
    public async Task Rule400_7_ACopyTakenWhileATriggerWaitsStampsItsLaterFiringWithTheNewObject()
    {
        var experiment = _game.Place(Alice, "Experiment One");
        var next = _game.Place(Alice, "Hill Giant", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.Enter(Alice, "Grizzly Bears");
        _game.Services.Triggers.PendingCount.Should().Be(1, "evolve waits for the stack");
        using var copy = new GameCopy(_game, withStack: false);

        await copy.MoveAsync(copy.Of(experiment), ZoneType.Hand);
        await copy.MoveAsync(copy.Of(experiment), ZoneType.Battlefield);
        await EnterAsync(copy, Alice, copy.Of(next));

        ((Permanent)copy.Of(experiment)).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1,
            "the new object evolves for its own trigger");
    }

    [Fact]
    public async Task Rule603_2g_TorporOrbsSuppressionIsCountedInTheCopyAndEndsThereWithoutGoingNegative()
    {
        // Wired by hand: the pool's Torpor Orb wires nothing (#5310).
        var orb = TorporOrbFactory.Create(Alice, _game.Services.Triggers, _game.Services.EventBus);
        _game.Enter(Alice, orb);
        var first = _game.Place(Alice, "Elvish Visionary", ZoneType.Hand);
        var second = _game.Place(Alice, "Elvish Visionary", ZoneType.Hand);
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        var hand = copy.Of(Alice).Zones.Hand.Count;
        var copiedOrb = (Permanent)copy.Of((Card)orb);
        copiedOrb.SetPhasedStatus(new(copy.Of(Alice).Id));
        copy.Services.Triggers.CreatureEtbTriggerSuppressionCount.Should().Be(0);
        _game.Services.Triggers.CreatureEtbTriggerSuppressionCount.Should().Be(1);
        copiedOrb.SetPhasedStatus(null);
        copy.Services.Triggers.CreatureEtbTriggerSuppressionCount.Should().Be(1);

        await EnterAsync(copy, Alice, copy.Of(first));
        copy.Of(Alice).Zones.Hand.Count.Should().Be(hand - 1, "no draw under the Orb");
        await copy.MoveAsync(copiedOrb, ZoneType.Graveyard);
        copy.Services.Triggers.CreatureEtbTriggerSuppressionCount.Should().Be(0);
        await EnterAsync(copy, Alice, copy.Of(second));

        copy.Of(Alice).Zones.Hand.Count.Should().Be(hand - 1, "one card left the hand, one was drawn");
        _game.Services.Triggers.CreatureEtbTriggerSuppressionCount.Should().Be(1);
    }

    // With Blood Moon it is a regression guard; without, it needs the carried trigger.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rule305_7_AValakutUnderBloodMoonTriggersNothingInTheCopy(bool moon)
    {
        if (moon) _game.Place(Carol, "Blood Moon");
        _game.Place(Alice, "Valakut, the Molten Pinnacle");
        for (var i = 0; i < 5; i++) _game.Place(Alice, "Mountain");
        var sixth = _game.Place(Alice, "Mountain", ZoneType.Hand);
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueYesNo(true);
        copy.Script(Alice).QueueTargets([copy.Of(Bob)]);

        await EnterAsync(copy, Alice, copy.Of(sixth));

        copy.Of(Bob).LifeTotal.Should().Be(moon ? 20 : 17);
        Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Rule113_6_AGrantedTriggerAndItsBearersOwnEachTriggerOnceInTheCopy()
    {
        var angel = _game.Place(Alice, "Sublime Archangel");
        var bears = _game.Place(Alice, "Grizzly Bears");
        _game.Services.Effects.SyncAbilityGrants();
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueAttackers(_ => new CombatPlan([new((Permanent)copy.Of(bears), copy.Of(Bob))]));

        await copy.RunTurnAsync(Alice, 1);

        // Two instances of exalted: the Angel's own, and the one it gives the other creatures.
        copy.Of(Bob).LifeTotal.Should().Be(16);
        angel.Zone.Should().Be(ZoneType.Battlefield);
        Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData("Noble Hierarch", 1)]
    [InlineData("Sublime Archangel", 2)]
    public async Task PendingExaltedResolvesOnTheAttackerInEachFork(string source, int instances)
    {
        _game.Place(Alice, source);
        var attacker = (Creature)_game.Place(Alice, "Memnite");
        var script = _game.Script(Alice);
        script.QueueAttackers(_ => new CombatPlan([new(attacker, Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var stack = _game.Services.Stack.GetAll().ToArray();
            stack.OfType<TriggeredAbility>().Should().HaveCount(instances);
            var effects = _game.Services.Effects.EffectCount;
            Task.Run(async () =>
            {
                using var copy = new GameCopy(_game, step: StepStateType.DeclareAttackers);
                using (var nested = copy.Fork())
                {
                    await nested.ResolveAsync();
                    nested.Services.Stack.Count.Should().Be(0);
                    (nested.Of(attacker).Power, nested.Of(attacker).Toughness).Should().Be((1 + instances, 1 + instances));
                    copy.Services.Stack.Count.Should().Be(instances);
                    copy.Of(attacker).Power.Should().Be(1);
                }
                await copy.ResolveAsync();
                copy.Services.Stack.Count.Should().Be(0);
                (copy.Of(attacker).Power, copy.Of(attacker).Toughness).Should().Be((1 + instances, 1 + instances));
            }).GetAwaiter().GetResult();
            _game.Services.Stack.GetAll().Should().Equal(stack);
            _game.Services.Effects.EffectCount.Should().Be(effects);
            (attacker.Power, attacker.Toughness).Should().Be((1, 1));
            return PriorityAction.Pass;
        });
        var resolved = _game.Record<StackObjectResolvedEvent>();

        await _game.RunTurnAsync(Alice);

        resolved.Count(e => e.StackObject is TriggeredAbility { KeywordName: "Exalted" }).Should().Be(instances);
        Bob.LifeTotal.Should().Be(19 - instances);
    }

    [Fact]
    public async Task Rule109_5_ACopiedTriggerBelongsToTheSourcesControllerNow()
    {
        var spear = (Permanent)_game.Place(Alice, "Monastery Swiftspear");
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        var alices = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.SetTurn(Bob);
        using (_game.Game.EnterScope()) _game.Services.Effects.Register(ControlEffects.Gain(spear, Bob));
        spear.Controller.Should().Be(Bob);
        using var copy = new GameCopy(_game, active: Bob);

        await CastAsync(copy, Alice, copy.Of(alices), "R", copy.Of(Carol));
        Power(copy.Of((Card)spear)).Should().Be(1, "Alice no longer controls it");
        await CastAsync(copy, Bob, copy.Of(bolt), "R", copy.Of(Carol));

        Power(copy.Of((Card)spear)).Should().Be(2);
        Power((Card)spear).Should().Be(1);
    }

    [Fact]
    public async Task Rule707_2_APermanentThatEnteredAsACopyTriggersOnceInTheCopy()
    {
        var arena = _game.Place(Bob, "Phyrexian Arena");
        var copier = _game.Place(Alice, "Copy Enchantment", ZoneType.Hand);
        _game.Script(Alice).QueueFromPile(arena);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "2U");
        (await _game.CastAsync(Alice, copier)).Should().BeTrue();
        await _game.ResolveAsync();
        ((Permanent)copier).Abilities.OfType<TriggeredAbility>().Should().ContainSingle("it entered as a copy of the Arena");
        using var copy = new GameCopy(_game);

        await copy.RunTurnAsync(Bob, 2);
        await copy.RunTurnAsync(Alice, 4);

        copy.Of(Bob).LifeTotal.Should().Be(19, "Bob's Arena, once");
        copy.Of(Alice).LifeTotal.Should().Be(19, "Alice's copy of it, once");
    }

    /// <summary>The rules triggers a copy makes for itself (the monarch's, speed's) are not carried
    /// a second time (CR 726.2, 702.179d).</summary>
    [Fact]
    public async Task Rule726_2_ACopyHasTheDesignationAndSpeedTriggersOnce()
    {
        _game.SetTurn(Alice);
        using (_game.Game.EnterScope())
        {
            _game.Game.BecomeMonarch(Alice).Should().BeTrue();
            SpeedRules.Change(Bob, 1);
        }
        var live = RegistrationInventory.Triggers(_game.Services).ToList();
        using var copy = new GameCopy(_game);

        RegistrationInventory.Triggers(copy.Services).Should().BeEquivalentTo(live);
        var hand = copy.Of(Alice).Zones.Hand.Count;
        await copy.BeginStepAsync(StepStateType.End);
        copy.Of(Alice).Zones.Hand.Count.Should().Be(hand + 1, "the monarch draws one card");
    }

    /// <summary>The initiative's triggers are the copy's own and the dungeon's room abilities are
    /// carried, so the holder ventures one room at their upkeep (CR 727.2, 309.5).</summary>
    [Fact]
    public async Task Rule727_2_ACopyVenturesOnceAtTheHoldersUpkeep()
    {
        _game.SetTurn(Alice);
        using (_game.Game.EnterScope())
        {
            _game.Game.TakeInitiative(Bob).Should().BeTrue();
            await _game.ResolveAsync();
        }
        Bob.Venture.Current!.Room.Should().Be(0);
        var live = RegistrationInventory.Triggers(_game.Services).ToList();
        using var copy = new GameCopy(_game);

        RegistrationInventory.Triggers(copy.Services).Should().BeEquivalentTo(live);
        copy.Script(Bob).QueueMode(0);
        await copy.RunTurnAsync(Bob, 2);

        copy.Of(Bob).Venture.Current!.Room.Should().BeOneOf([1, 2], "one venture moves one room down");
        Bob.Venture.Current!.Room.Should().Be(0);
    }

    /// <summary>The Ring's emblem triggers are carried, and read the copy's own Ring, so a tempt in
    /// the copy makes no second set (CR 701.54c).</summary>
    [Fact]
    public void Rule701_54c_ACopyHasTheRingAndItsTriggersOnce()
    {
        var bears = (Permanent)_game.Place(Carol, "Grizzly Bears");
        _game.SetTurn(Carol);
        using (_game.Game.EnterScope())
        {
            for (var i = 0; i < 2; i++)
                Carol.TheRingTemptsYou(bears, _game.Services.EventBus, _game.Services.Triggers, () => _game.Players);
        }
        using var copy = new GameCopy(_game, active: Carol);
        var copied = (Permanent)copy.Of((Card)bears);
        var registered = copy.Services.Triggers.Registered.Count;
        registered.Should().Be(_game.Services.Triggers.Registered.Count);

        using (copy.Game.EnterScope())
            copy.Of(Carol).TheRingTemptsYou(copied, copy.Services.EventBus, copy.Services.Triggers,
                () => copy.Game.Players);

        copy.Services.Triggers.Registered.Count.Should().Be(registered, "the copy has its Ring already");
        copy.Of(Carol).Ring!.IsRingBearer(copied).Should().BeTrue();
        copy.Of(Carol).Ring!.TemptCount.Should().Be(3);
        Carol.Ring!.TemptCount.Should().Be(2);
    }

    /// <summary>The copy moves its own designation: the emblem's effects on the old bearer end there, and the live bearer
    /// keeps its own (CR 701.54a, c).</summary>
    [Fact]
    public void Rule701_54a_ACopyMovesTheDesignationOnItsOwn()
    {
        var bears = (Permanent)_game.Place(Carol, "Grizzly Bears");
        var other = (Permanent)_game.Place(Carol, "Runeclaw Bear");
        using (_game.Game.EnterScope()) Carol.TheRingTemptsYou(bears, _game.Services.EventBus, _game.Services.Triggers);
        using var copy = new GameCopy(_game, active: Carol);
        var (first, second) = ((Permanent)copy.Of((Card)bears), (Permanent)copy.Of((Card)other));

        using (copy.Game.EnterScope())
        {
            copy.Of(Carol).TheRingTemptsYou(first, copy.Services.EventBus, copy.Services.Triggers);
            Legendary(first).Should().BeTrue("the same creature stays the bearer");
            copy.Of(Carol).TheRingTemptsYou(second, copy.Services.EventBus, copy.Services.Triggers);
        }

        copy.Of(Carol).Ring!.RingBearer.Should().BeSameAs(second);
        Legendary(first).Should().BeFalse();
        Legendary(second).Should().BeTrue();
        Carol.Ring!.RingBearer.Should().BeSameAs(bears);
        Legendary(bears).Should().BeTrue();

        static bool Legendary(Permanent creature) =>
            creature.GetEffectiveSupertypes().Contains(Majik.Core.Cards.Types.CardSupertype.Legendary);
    }

    // Regression guard: passes without #5823, which must not give the copy a second speed trigger.
    [Fact]
    public async Task Rule702_179d_SpeedIncreasesOnceInTheCopy()
    {
        _game.SetTurn(Alice);
        using (_game.Game.EnterScope()) SpeedRules.Change(Alice, 1);
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        using var copy = new GameCopy(_game);

        await CastAsync(copy, Alice, copy.Of(bolt), "R", copy.Of(Bob));

        copy.Of(Alice).Speed.Should().Be(2);
        Alice.Speed.Should().Be(1);
    }

    /// <summary>A fork reports the unsupported attack registration until the live cleanup
    /// expires it (CR 603.7a, 603.7c, 514.2). A later fork can play the next attack.</summary>
    [Fact]
    public async Task Rule603_7c_AThisTurnAttackTriggerDoesNotOutliveItsTurnInTheCopy()
    {
        var camp = _game.Place(Alice, "Dalkovan Encampment");
        var memnite = _game.Place(Alice, "Memnite");
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "2W");
        var grant = camp.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility);
        (await _game.ActivateAsync(Alice, grant)).Should().BeTrue();
        await _game.ResolveAsync();
        var waiting = Assert.Single(_game.Services.Triggers.WaitingOrDelayed);
        var incomplete = Assert.Throws<IncompleteStackCopyException>(() => new GameCopy(_game));
        incomplete.Occurrences.Should().Equal(
            new TriggerOccurrenceIssue(TriggerOccurrenceLocation.DelayedRegistration, 0, waiting.Id,
                null, StackCopyReason.UnsupportedTrigger));

        await _game.RunTurnAsync(Alice);
        _game.Services.Triggers.WaitingOrDelayed.Should().BeEmpty();
        using var copy = new GameCopy(_game);
        copy.Script(Alice).QueueAttackers(_ => new CombatPlan([new((Permanent)copy.Of(memnite), copy.Of(Bob))]));

        await copy.RunTurnAsync(Bob, 2);
        await copy.RunTurnAsync(Carol, 3);
        await copy.RunTurnAsync(Alice, 4);

        copy.Of(Bob).LifeTotal.Should().Be(19, "Memnite attacks alone: the ability ended with its turn");
        Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Rule603_2_ACopyOfACopyHasTheSameTriggers()
    {
        var spear = _game.Place(Alice, "Monastery Swiftspear");
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.SetTurn(Alice);
        using var copy = new GameCopy(_game);
        using var nested = copy.Fork();

        RegistrationInventory.Triggers(nested.Services).Should()
            .BeEquivalentTo(RegistrationInventory.Triggers(_game.Services));
        await CastAsync(nested, copy.Of(Alice), nested.Of((Card)copy.Of(bolt)), "R", nested.Of(copy.Of(Bob)));

        Power(nested.Of(copy.Of(spear))).Should().Be(2);
    }
}
