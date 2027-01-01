using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Stack;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.StateMachine;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LiveGraveyardBoundInAGameTests(ITestOutputHelper output)
{
    private const string Julian = "Julian Bashir, Frontier Doctor";

    [Fact]
    public async Task TheAnnouncedEntryRoundTripsThroughTheTriggerProof()
    {
        var card = Assert.IsType<CardEntity>(EmbeddedCardRepository.Shared.GetByName("Dune Drifter"));
        var family = new TriggeredLineFamily();
        var reading = Assert.Single(PrintedLines.Of(card).Select(line => family.Read(card, line)).OfType<LineReading>());
        var proof = ProofRunner.For(new TriggeredLineProof());
        await proof.Baseline(reading);
        Assert.True(await proof.KillsLineRemoval(reading));
        foreach (var mutation in proof.Mutations(reading).Cast<LineReading>())
            Assert.True(await proof.Kills(reading, mutation), mutation.Parameters);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AttackerOffersCreaturesWithinItsCurrentPower(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        var small = game.Place(you, "Savannah Lions", ZoneType.Graveyard);
        var large = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.Script(you).QueueTargets([small]);
        Attack(game, source);

        await game.RunTurnAsync(you);

        var request = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Same(small, Assert.Single(request.LegalCandidates));
        Assert.Equal(ZoneType.Battlefield, small.Zone);
        Assert.Equal(ZoneType.Graveyard, large.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnforgivingOneRecountsModifiedCreaturesAfterTheSourceLeaves(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Unforgiving One"));
        source.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var target = game.Place(you, "Savannah Lions", ZoneType.Graveyard);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.OnStack());
            ScenarioKit.Leave(game, source, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Same(target, Assert.Single(Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates));
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PowerIsCheckedAgainAfterAResponse(bool fourSeats, bool shrink)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var target = game.Place(you, "Vampire Nighthawk", ZoneType.Graveyard);
        var variable = game.Place(you, "Stonecoil Serpent", ZoneType.Graveyard);
        var front = game.Place(you, "Tangled Florahedron // Tangled Vale", ZoneType.Graveyard);
        var adventurer = game.Place(you, "Bonecrusher Giant // Stomp", ZoneType.Graveyard);
        var prepared = game.Place(you, "Bloodline Recollector // Ancestral Craving", ZoneType.Graveyard);
        var dear = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var response = game.Place(you, shrink ? "Disfigure" : "Giant Growth", ZoneType.Hand);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal(new[] { target, variable, front, adventurer, prepared }.ToHashSet(), request.LegalCandidates.Cast<Card>().ToHashSet());
            return [target];
        };
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.OnStack());
            game.AddMana(you, shrink ? "B" : "G");
            game.Script(you).QueueTargets([source]);
            return new PriorityAction.CastSpell(response, [source]);
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Equal(shrink ? ZoneType.Graveyard : ZoneType.Battlefield, target.Zone);
        Assert.Equal(ZoneType.Graveyard, variable.Zone);
        Assert.Equal(ZoneType.Graveyard, dear.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BlinkUsesTheOldSourcesPowerButInvalidatesAnOldTarget(bool fourSeats, bool blinkTarget)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        source.Counters.Add(CounterType.PlusOnePlusOne, 3);
        var target = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            using var scope = game.Game.EnterScope();
            if (blinkTarget)
            {
                game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Exile);
                game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Graveyard);
            }
            else
            {
                ScenarioKit.Leave(game, source, ZoneType.Exile);
                game.Enter(you, source);
                Assert.Equal(1, source.GetEffectivePower());
            }
            return PriorityAction.Pass;
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Equal(blinkTarget ? ZoneType.Graveyard : ZoneType.Battlefield, target.Zone);
    }

    // CR 400.7, 603.3d: the first attack finds no target, so its ability never reaches the stack. The attack of the object
    // the source has become since is measured by that object, at the offer and as it resolves.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttackWithoutATargetLeavesNothingToTheReturnedAttacker(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        Attack(game, source);
        await game.RunTurnAsync(you);
        Assert.Empty(game.Script(you).TargetRequestsSeen);

        ScenarioKit.Leave(game, source, ZoneType.Exile);
        game.Enter(you, source);
        source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var target = game.Place(you, "Vampire Nighthawk", ZoneType.Graveyard);
        game.Script(you).QueueTargets([target]);
        Attack(game, source);
        await game.RunTurnAsync(you, turn: 4);

        Assert.Same(target, Assert.Single(Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates));
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    // CR 700.9, 702.26b: Equipment that phased out in answer modifies nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhasedOutEquipmentDoesNotModifyACreature(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Unforgiving One"));
        var equipment = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Bonesplitter"));
        using (game.Game.EnterScope()) equipment.AttachTo(source);
        var target = game.Place(you, "Savannah Lions", ZoneType.Graveyard);
        var ripple = game.Place(you, "Reality Ripple", ZoneType.Hand);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(you, "1U");
            game.Script(you).QueueTargets([equipment]);
            return new PriorityAction.CastSpell(ripple, [equipment]);
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Same(target, Assert.Single(game.Script(you).TargetRequestsSeen[0].LegalCandidates));
        Assert.True(equipment.IsPhasedOut);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    [Theory]
    [InlineData(false, -1)]
    [InlineData(false, 0)]
    [InlineData(true, -1)]
    [InlineData(true, 0)]
    public async Task ZeroManaValueStillRequiresNonnegativePower(bool fourSeats, int power)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsType<Creature>(game.Place(you, Julian));
        source.DefinePowerToughnessModifier(power < 0
            ? new PowerToughnessModifier(static _ => -2, static _ => 0)
            : new PowerToughnessModifier(static _ => -1, static _ => 0));
        var target = game.Place(you, "Stonecoil Serpent", ZoneType.Graveyard);
        var zero = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal(new[] { target, zero }.ToHashSet(), request.LegalCandidates.Cast<Card>().ToHashSet());
            return [zero];
        };
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Equal(power < 0 ? ZoneType.Graveyard : ZoneType.Battlefield, zero.Zone);
        Assert.Equal(power < 0 ? 0 : 1, game.Script(you).TargetRequestsSeen.Count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task InlinePowerComparisonUsesTheNegativeOrZeroLastKnownPower(int power)
    {
        using var game = NewGame(false);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Gurgling Anointer"));
        source.DefinePowerToughnessModifier(power < 0
            ? new PowerToughnessModifier(static _ => -2, static _ => 0)
            : new PowerToughnessModifier(static _ => -1, static _ => 0));
        var zero = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        game.Script(you).QueueTargets([zero]);

        DiesDrawProof.Kill(game, source);
        await game.ResolveAsync();

        Assert.Equal(power < 0 ? ZoneType.Graveyard : ZoneType.Battlefield, zero.Zone);
        Assert.Equal(power < 0 ? 0 : 1, game.Script(you).TargetRequestsSeen.Count);
    }

    [Fact]
    public void TwoAttackersCannotBothSpendTheSameReturn()
    {
        using var game = NewGame(false);
        var you = game.Alice;
        var first = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Unforgiving One"));
        var second = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Unforgiving One"));
        first.Counters.Add(CounterType.PlusOnePlusOne, 1);
        second.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var only = game.Place(you, "Walking Corpse", ZoneType.Graveyard);
        var firstOffer = GraveyardReturnPolicy.AttackOffers(first);
        var secondOffer = GraveyardReturnPolicy.AttackOffers(second);
        Assert.Same(only, Assert.Single(firstOffer).Card);
        Assert.Same(only, Assert.Single(secondOffer).Card);

        HashSet<ICard>? reserved = null;
        Assert.True(GraveyardReturnPolicy.ReserveBest(firstOffer, ref reserved) > 0);
        Assert.Equal(0, GraveyardReturnPolicy.ReserveBest(secondOffer, ref reserved));
    }

    // CR 603.3d: with no event there is no "that much", so the bound admits nothing, and nothing is thrown.
    [Fact]
    public void ACombatDamageBoundAdmitsNothingWithoutItsFiring()
    {
        using var game = NewGame(false);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        var trigger = Assert.Single(source.Abilities.OfType<TriggeredAbility>());
        var target = Assert.Single(trigger.TargetRequests).Spec;
        // A card of mana value 0 is the one a bound of 0 would admit.
        var free = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        var choiceWithoutFiring = new TargetChooser(you, source);

        Assert.Empty(TargetEvaluator.Pool(target, game.Context(you), choiceWithoutFiring));
        Assert.False(TargetEvaluator.IsCandidate(target, free, game.Context(you), choiceWithoutFiring));
        var zero = choiceWithoutFiring with { EventAmount = 0 };
        Assert.Same(free, Assert.Single(TargetEvaluator.Pool(target, game.Context(you), zero)));
        Assert.True(TargetEvaluator.IsCandidate(target, free, game.Context(you), zero));
    }

    // The same for every number a firing carries as its amount, negated or scaled too; one counted from the game has it.
    [Fact]
    public void EveryBoundThatReadsTheFiringsAmountHasNoneWithoutIt()
    {
        using var game = NewGame(false);
        var damage = new QuantityDef.TriggeringCombatDamage();
        var reads = new (QuantityDef Number, int WithThree)[]
        {
            (damage, 3),
            (new QuantityDef.TriggeringSpellManaValue(), 3),
            (new QuantityDef.TriggeringCastTargetCount(), 3),
            (new QuantityDef.TriggeringEventAmount(TriggerAmountKind.LifeGain), 3),
            (new QuantityDef.Scaled(damage, 2), 6),
            (new QuantityDef.Negated(damage), -3),
        };
        var graveyard = new ZoneSelector(ZoneType.Graveyard, ObjectFilter.OwnedByYou);
        int Maximum(QuantityDef number, int? amount) =>
            new GraveyardManaValueSelector(graveyard, number).ReadMaximum(game.Context(game.Alice), game.Alice, null, null, amount);

        foreach (var (number, withThree) in reads)
        {
            Assert.Equal(-1, Maximum(number, null));
            Assert.Equal(0, Maximum(number, 0));
            Assert.Equal(withThree, Maximum(number, 3));
        }
        Assert.Equal(2, Maximum(QuantityDef.Of(2), null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeekOutGrowsTheAttackerBeforeTheReturnOffer(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        var target = game.Place(you, "Walking Corpse", ZoneType.Graveyard);
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            using var scope = game.Game.EnterScope();
            Fx.DrawCardsForTests(you, 1);
            return PriorityAction.Pass;
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttackAndItsCopyUseTheAttackerAfterItChangesController(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = ScenarioKit.Steal(game, game.Bob, you, Julian);
        source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var target = game.Place(you, "Vampire Nighthawk", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Savannah Lions", ZoneType.Graveyard);
        game.Script(you).QueueTargets([target]);
        var copied = false;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            using var scope = game.Game.EnterScope();
            source.ChangeController(game.Bob);
            var stack = game.Services.Stack;
            var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>(),
                entry => entry.Object is TriggeredAbility);
            var copy = Assert.IsType<TriggeredAbility>(OntoTheStack.TryCopyTrigger(stack, original, you, game.Services.EventBus));
            Assert.Same(you, copy.Controller);
            Assert.Same(source, copy.Source);
            copied = true;
            return PriorityAction.Pass;
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.True(copied);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.Same(you, target.Controller);
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AValuableLegalReturnMakesAnAttackWorthwhile(bool fourSeats, bool desktopBot)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        source.Counters.Add(CounterType.PlusOnePlusOne, 3);
        source.ClearSummoningSickness();
        foreach (var foe in game.Players.Skip(1)) game.Place(foe, desktopBot ? "Wall of Omens" : "Colossal Dreadmaw");
        var first = game.Place(you, "Savannah Lions", ZoneType.Graveyard);
        var best = game.Place(you, "Hill Giant", ZoneType.Graveyard);
        var dear = game.Place(you, "Serra Angel", ZoneType.Graveyard);
        IPlayerAgent agent = desktopBot
            ? new BotPlayerAgent(you, new BotConfig("Midrange", Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(you, agent);
        game.SetTurn(you);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, best.Zone);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, dear.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AGraveyardOfferScalesWithItsCards(int count)
    {
        using var game = NewGame(false);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        for (var i = 0; i < count; i++)
            game.Place(you, i % 2 == 0 ? "Savannah Lions" : "Hill Giant", ZoneType.Graveyard);
        var trigger = Assert.Single(source.Abilities.OfType<TriggeredAbility>(),
            trigger => trigger.Definition?.When is TriggerDef.AttacksSelf);
        var live = Assert.Single(trigger.TargetRequests).Spec;
        var zone = Assert.IsType<GraveyardManaValueSelector>(live.Filter).Basis;
        var fixedBound = live with { Filter = zone with { Filter = zone.Filter & ObjectFilter.CardManaValueAtMost(1) } };
        var chooser = new TargetChooser(you, source) { SourceObject = source.Ref };
        var context = game.Context(you);

        using var scope = game.Game.EnterScope();
        var expected = TargetEvaluator.Pool(fixedBound, context, chooser);
        var offered = TargetEvaluator.Pool(live, context, chooser);
        Assert.Equal((count + 1) / 2, offered.Count);
        Assert.Equal(expected.Cast<Card>().Select(card => card.Ref), offered.Cast<Card>().Select(card => card.Ref));

        const int repetitions = 32;
        var fixedBytes = AllocationMeasurement.MeasureBytes(() => OfferRepeatedly(fixedBound))
            .ForGrowthBaseline("fixed graveyard offer");
        var liveBytes = AllocationMeasurement.MeasureBytes(() => OfferRepeatedly(live))
            .AtMost(fixedBytes + 512 * repetitions, "live bound allocation is independent of graveyard size");
        output.WriteLine($"{count} candidates, {offered.Count} admitted. Fixed {fixedBytes / repetitions}, live {liveBytes / repetitions} allocated bytes per offer.");

        void OfferRepeatedly(TargetSpec spec)
        {
            for (var i = 0; i < repetitions; i++) TargetEvaluator.Pool(spec, context, chooser);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 2)]
    public async Task AnEnteringVehicleUsesTheXOfItsSpell(bool fourSeats, int x)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var drifter = game.Place(you, "Dune Drifter", ZoneType.Hand);
        var zero = game.Place(you, "Ornithopter", ZoneType.Graveyard);
        var two = game.Place(you, "Walking Corpse", ZoneType.Graveyard);
        var three = game.Place(you, "Vampire Nighthawk", ZoneType.Graveyard);
        var chosen = x == 0 ? zero : two;
        game.SetTurn(you);
        game.Script(you).QueueTargets([chosen]);

        await ScenarioKit.CastForX(game, you, drifter, x, x == 0 ? "WB" : "CCWB");
        await game.ResolveAsync();

        var offer = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal(x == 0 ? new[] { zero } : [zero, two], offer.LegalCandidates.Cast<Card>());
        Assert.Equal(ZoneType.Battlefield, chosen.Zone);
        Assert.Equal(ZoneType.Graveyard, three.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APhasedOutAttackerStillSuppliesItsLastKnownPower(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Julian));
        source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        var target = game.Place(you, "Vampire Nighthawk", ZoneType.Graveyard);
        var slip = game.Place(you, "Slip Out the Back", ZoneType.Hand);
        var incarnation = source.Ref;
        game.Script(you).QueueTargets([target]);
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(you, "U");
            game.Script(you).QueueTargets([source]);
            return new PriorityAction.CastSpell(slip, [source]);
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, target.Zone);
        Assert.True(source.IsPhasedOut);
        Assert.Equal(incarnation, source.Ref);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpToOnePutsTheAbilityOnTheStackWithNoEligibleCard(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var frame = TriggerProductGame.Frame("Whenever this creature attacks",
            "return up to one target permanent card with mana value less than or equal to this creature's power "
            + "from your graveyard to the battlefield");
        var definition = CardDefinition.Creature("Fixture Attacker", "", 1, 3).WithAbility(frame).Build();
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, DefinitionBuild.Build(definition, you)));
        var dear = game.Place(you, "Mind Stone", ZoneType.Graveyard);
        var room = game.Place(you, "Bottomless Pool // Locker Room", ZoneType.Graveyard);
        Assert.Equal(6, CurrentCharacteristics.ManaValue(room));
        var reachedPriority = false;
        game.Script(you).OtherTargets = request =>
        {
            Assert.Empty(request.LegalCandidates);
            return [];
        };
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.OnStack()));
            Assert.All(trigger.ChosenTargets, Assert.Empty);
            reachedPriority = true;
            return PriorityAction.Pass;
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.True(reachedPriority);
        Assert.Equal(ZoneType.Graveyard, dear.Zone);
        Assert.Equal(ZoneType.Graveyard, room.Zone);
    }

    private static void Attack(TestGame game, Permanent source)
    {
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
    }

    private static TestGame NewGame(bool fourSeats)
    {
        var library = new TestSeat(Deck: Enumerable.Repeat("Island", 20).ToArray());
        return new TestGame(alice: library, bob: library, carol: fourSeats ? library : null,
            dave: fourSeats ? library : null, playersGame: true);
    }
}
