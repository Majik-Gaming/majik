using System.Reflection;
using FluentAssertions;
using Majik.Bot.Tests.FullGameGate;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Invariants;

/// <summary>
/// #4465 — each invariant is shown a state that breaks it: a rule that counts
/// zero violations in the gate must be able to count one. The states are built
/// by hand on purpose; a legal game must not be able to reach them.
/// </summary>
public class InvariantDetectionTests
{
    private readonly GameFacade _facade = GameFacade.Create("A", "B", Array.Empty<ICard>(), Array.Empty<ICard>());
    private readonly Dictionary<Guid, (string Name, Player Owner)> _starting = new();

    private InvariantContext Game(StepStateType step = StepStateType.PreCombatMain) => new()
    {
        Services = _facade.Alice.Game!.Services,
        Players = new[] { _facade.Alice, _facade.Bob },
        StartingCards = _starting,
        Step = step,
        Turn = 1,
    };

    private Creature Put(ZoneType zone, string name = "Bear", int toughness = 2)
    {
        var card = new Creature(name, "{1}{G}", 2, toughness);
        card.SetOwner(_facade.Alice);
        card.SetController(_facade.Alice);
        _facade.Place(_facade.Alice, card, zone);
        _starting[card.InstanceId] = (name, _facade.Alice);
        return card;
    }

    private static IEnumerable<string> Kinds(IInvariant invariant, InvariantContext game) =>
        invariant.Check(game).Select(f => f.Kind);

    [Fact]
    public void CardZones_ACardInTwoZones_AndAVanishedCard_AreFound()
    {
        var card = Put(ZoneType.Hand);
        _facade.Alice.Zones.Graveyard.AddCard(card);
        _starting[Guid.NewGuid()] = ("Lost", _facade.Alice);

        Kinds(new CardZoneInvariant(), Game()).Should().Contain("in-two-zones|Bear").And.Contain("card-vanished|Lost");
    }

    /// <summary>CR 702.26b, 702.26d: the rules no longer see a phased-out permanent, but it has not left the battlefield.</summary>
    [Fact]
    public void CardZones_APhasedOutPermanent_IsStillOnTheBattlefield()
    {
        var bear = Put(ZoneType.Battlefield);
        bear.SetPhasedStatus(new PhasedStatus(_facade.Alice.Id));

        _facade.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        Kinds(new CardZoneInvariant(), Game()).Should().BeEmpty();
    }

    [Fact]
    public void CardZones_AVanishedCard_IsFoundWhileAnotherCardIsPhasedOut()
    {
        var bear = Put(ZoneType.Battlefield);
        bear.SetPhasedStatus(new PhasedStatus(_facade.Alice.Id));
        var lost = Put(ZoneType.Hand, "Lost");
        _facade.Alice.Zones.Hand.RemoveCard(lost).Should().BeTrue();

        Kinds(new CardZoneInvariant(), Game()).Should().Equal("card-vanished|Lost");
    }

    [Fact]
    public void StateBasedActions_ZeroToughness_AndADeadPlayerStillPlaying_ArePending()
    {
        Put(ZoneType.Battlefield, "Husk", toughness: 0);
        _facade.Bob.LoseLife(20);

        Kinds(new PendingStateBasedActionInvariant(), Game()).Should().Contain("704.5f|Husk").And.Contain("704.5a|player");
    }

    private static InvariantContext Game(TestGame game) => new()
    {
        Services = game.Services,
        Players = game.Players,
        StartingCards = new Dictionary<Guid, (string Name, Player Owner)>(),
        Step = StepStateType.PreCombatMain,
        Turn = 1,
    };

    /// <summary>CR 303.4a, 704.5m — Animate Dead is on a card in a graveyard while its trigger waits, and
    /// Paradox Haze is on a player: both legal. A creature Aura left on a card in a graveyard is not.</summary>
    [Fact]
    public void StateBasedActions_AnAuraOnWhatItEnchants_IsNotPending_AndAStrandedOneIs()
    {
        using var game = new TestGame();
        var dead = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var animate = (Permanent)game.Enter(game.Alice, "Animate Dead");
        animate.Enchanted.Should().BeSameAs(dead);
        var haze = (Permanent)game.Place(game.Alice, "Paradox Haze", ZoneType.Battlefield);
        haze.AttachAura(game.Bob);
        Kinds(new PendingStateBasedActionInvariant(), Game(game)).Should().BeEmpty();

        var stranded = (Permanent)game.Place(game.Alice, "Pacifism", ZoneType.Battlefield);
        stranded.AttachAura(dead);
        Kinds(new PendingStateBasedActionInvariant(), Game(game)).Should().Equal("704.5m|Pacifism");
    }

    [Fact]
    public void PendingTriggers_AWaitingTrigger_IsFound()
    {
        var source = Put(ZoneType.Battlefield);
        _facade.Triggers.EnqueuePending(new TriggeredAbility(source, _facade.Alice,
            new EventTriggerCondition<Majik.Core.Events.TurnStartedEvent>((_, _) => false)));

        Kinds(new PendingTriggerInvariant(), Game()).Should().Equal("trigger-waiting");
    }

    [Fact]
    public void PermanentStatus_ATappedCardInAGraveyard_IsFound()
    {
        var card = Put(ZoneType.Battlefield);
        card.Tap();
        // A move that skips the zone setter's reset.
        _facade.Alice.Zones.Battlefield.RemoveCard(card);
        _facade.Alice.Zones.Graveyard.AddCard(card);
        var state = typeof(Permanent).GetProperty("State", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(card)!;
        typeof(PermanentState).GetProperty(nameof(PermanentState.IsTapped))!.SetValue(state, true);

        Kinds(new PermanentStatusInvariant(), Game()).Should().Equal("tapped|Graveyard");
    }

    [Fact]
    public void Combat_AnAttackerOutsideTheCombatPhase_IsFound()
    {
        LiveAttack.Declare(_facade.Alice, _facade.Bob, Put(ZoneType.Battlefield));

        Kinds(new CombatStateInvariant(), Game(StepStateType.PostCombatMain)).Should().Equal("outside-combat");
        Kinds(new CombatStateInvariant(), Game(StepStateType.DeclareBlockers)).Should().BeEmpty();
    }

    /// <summary>#4608 — the combat record names objects and players by
    /// reference: each must be one this game has, or had.</summary>
    [Fact]
    public void Combat_AReferenceThatDoesNotResolve_IsFound()
    {
        var attacker = Put(ZoneType.Battlefield);
        var neverInTheGame = new Creature("Ghost", "{1}{G}", 2, 2);
        var combat = LiveAttack.Begin(_facade.Alice);
        combat.PutAttacking(attacker, new AttackTarget(Guid.NewGuid(), new ObjectRef(Guid.NewGuid(), 1)));
        combat.PutBlocking(neverInTheGame, attacker);
        combat.PutAttacking(neverInTheGame, AttackTarget.Player(_facade.Bob));

        Kinds(new CombatStateInvariant(), Game(StepStateType.DeclareBlockers)).Should().BeEquivalentTo(
            "unresolved-defending-player", "unresolved-attacked-permanent",
            "unresolved-attacker", "unresolved-blocker");
    }

    /// <summary>CR 400.7, 506.4 — a creature that has left is still named by
    /// the record, and its last known information answers for it.</summary>
    [Fact]
    public void Combat_AnAttackerThatHasDied_StillResolves()
    {
        var attacker = Put(ZoneType.Battlefield);
        LiveAttack.Declare(_facade.Alice, _facade.Bob, attacker);
        _facade.Alice.Game!.Services.Zones.MoveCard(attacker, ZoneType.Battlefield, ZoneType.Graveyard);

        Kinds(new CombatStateInvariant(), Game(StepStateType.DeclareBlockers)).Should().BeEmpty();
    }

    [Fact]
    public void ManaPools_ManaLeftAfterAStep_IsFound_UnlessItDoesNotEmpty()
    {
        _facade.Alice.AddManaToPool(ManaCost.Parse("{G}"), source: default, Majik.Core.Mana.ManaDuration.Turn);
        Kinds(new ManaPoolEmptiesInvariant(), Game()).Should().BeEmpty();

        _facade.Alice.AddManaToPool(ManaCost.Parse("{G}"));
        Kinds(new ManaPoolEmptiesInvariant(), Game()).Should().Equal("floating-mana");
    }

    [Fact]
    public void ManaPools_AUnitNoObjectMade_IsFound()
    {
        var source = Put(ZoneType.Battlefield);
        _facade.Alice.AddManaToPool(ManaCost.Parse("{G}"), source.Ref, Majik.Core.Mana.ManaDuration.Step);
        Kinds(new ManaUnitSourceInvariant(), Game()).Should().BeEmpty();

        _facade.Alice.AddManaToPool(ManaCost.Parse("{G}"), source: default, Majik.Core.Mana.ManaDuration.Step);
        Kinds(new ManaUnitSourceInvariant(), Game()).Should().Equal("mana-without-source");
    }

    [Fact]
    public void ManaPools_AUnitWithNoDuration_IsFound()
    {
        var source = Put(ZoneType.Battlefield);
        _facade.Alice.AddManaToPool(ManaCost.Parse("{G}"), source.Ref, (Majik.Core.Mana.ManaDuration)99);

        Kinds(new ManaUnitSourceInvariant(), Game()).Should().Equal("mana-without-duration");
    }

    [Fact]
    public void Stack_AnObjectLeftWhenAStepEnds_IsFound()
    {
        var stack = _facade.Alice.Game!.Services.Stack;
        stack.Push(new TriggeredAbility(Put(ZoneType.Battlefield), _facade.Alice,
            new EventTriggerCondition<Majik.Core.Events.TurnStartedEvent>((_, _) => false)));
        var game = Game();
        game.Stack = stack;

        Kinds(new StackEmptyAtStepEndInvariant(), game).Should().Equal("stack-not-empty");
    }

    private TakenAction Taken(PriorityAction action, ICard card, StepStateType step, string? stateBefore = null,
        string? refusal = null) => new()
    {
        Actor = _facade.Alice,
        Action = action,
        ByChaos = true,
        Card = card,
        ZoneBefore = card.Zone,
        StateBefore = stateBefore,
        ActivationRefusal = refusal,
        Turn = 1,
        Step = step,
        OwnTurn = true,
        StackWasEmpty = true,
        LandPlaysAllowed = 1,
        LandPlaysCounted = 0,
    };

    [Fact]
    public void LandPlays_ASecondLandInATurn_AndOneOutsideAMainPhase_AreFound()
    {
        var land = new Land("Forest");
        var invariant = new LandPlayInvariant();
        IEnumerable<string> Play(StepStateType step)
        {
            var game = Game(step);
            var taken = Taken(new PriorityAction.PlayLand(land), land, step);
            taken.EnteredBattlefield = true;
            game.CompletedAction = taken;
            return Kinds(invariant, game).ToList();
        }

        Play(StepStateType.PreCombatMain).Should().BeEmpty();
        Play(StepStateType.Upkeep).Should().Contain("over-allowance").And.Contain("outside-own-main-phase")
            .And.Contain("play-not-counted");
    }

    [Fact]
    public void OfferedActions_AReversedCast_IsFound()
    {
        var card = Put(ZoneType.Hand);
        var game = Game();
        var taken = Taken(new PriorityAction.CastSpell(card, Array.Empty<object>()), card, StepStateType.PreCombatMain);
        taken.Reversals.Add("not legal");
        game.CompletedAction = taken;

        Kinds(new OfferedIsExecutableInvariant(), game).Should().Equal("cast|Bear");
    }

    [Fact]
    public void AReversedActivation_ThatLeftAChange_IsFound()
    {
        var card = Put(ZoneType.Battlefield);
        var game = Game();
        var taken = Taken(new PriorityAction.ActivateAbility(new ActivatedAbility(card, _facade.Alice), []),
            card, StepStateType.PreCombatMain, game.Fingerprint(game.Stack));
        game.CompletedAction = taken;
        Kinds(new ReversedProposalInvariant(), game).Should().BeEmpty();

        card.Tap();
        taken.StateAfterReversal = game.Fingerprint(game.Stack);

        Kinds(new ReversedProposalInvariant(), game).Should().Equal("refused activation left a change");
    }

    // CR 602.2: the permission is the ability's, so one permanent can hold an ability for every player and one for its
    // controller alone.
    [Fact]
    public void AnActivationByAPlayerWhoMayNot_IsFound()
    {
        var card = Put(ZoneType.Battlefield);
        var anyPlayers = new ActivatedAbility(card, _facade.Alice) { AnyPlayerMayActivate = true };
        var controllers = new ActivatedAbility(card, _facade.Alice);
        var mana = new ManaAbility(card, _facade.Alice, ManaCost.Parse("G"));
        card.AddAbility(anyPlayers);
        card.AddAbility(controllers);
        card.AddAbility(mana);
        var game = Game();
        IEnumerable<string> Activated(PriorityAction action, Player activator)
        {
            game.CompletedAction = Taken(action, card, StepStateType.PreCombatMain,
                refusal: InvariantMonitor.Refusal(action, activator));
            game.CompletedAction.Announced = true;
            return Kinds(new ActivationPermissionInvariant(), game).ToList();
        }

        Activated(new PriorityAction.ActivateAbility(anyPlayers, []), _facade.Alice).Should().BeEmpty();
        Activated(new PriorityAction.ActivateAbility(anyPlayers, []), _facade.Bob).Should().BeEmpty();
        Activated(new PriorityAction.ActivateAbility(controllers, []), _facade.Alice).Should().BeEmpty();
        Activated(new PriorityAction.ActivateAbility(controllers, []), _facade.Bob)
            .Should().Equal("activation without permission");
        Activated(new PriorityAction.ActivateManaAbility(card, mana), _facade.Alice).Should().BeEmpty();
        Activated(new PriorityAction.ActivateManaAbility(card, mana), _facade.Bob)
            .Should().Equal("activation without permission");
        InvariantCatalog.ForOneGame().Should().ContainSingle(i => i is ActivationPermissionInvariant);
    }

    [Fact]
    public void AReversedCast_ThatLeftAChange_IsFound()
    {
        var card = Put(ZoneType.Hand);
        var land = Put(ZoneType.Battlefield, "Mana Source");
        var game = Game();
        game.CompletedAction = Taken(new PriorityAction.CastSpell(card, Array.Empty<object>()),
            card, StepStateType.PreCombatMain, game.Fingerprint(game.Stack));
        Kinds(new ReversedProposalInvariant(), game).Should().BeEmpty();

        land.Tap();
        game.CompletedAction.StateAfterReversal = game.Fingerprint(game.Stack);

        Kinds(new ReversedProposalInvariant(), game).Should().Equal("refused cast left a change");
    }

    [Fact]
    public void ChangesAfterTheCastWasReversed_DoNotCountAsPartOfTheCast()
    {
        var card = Put(ZoneType.Hand);
        var land = Put(ZoneType.Battlefield, "Mana Source");
        var game = Game();
        var before = game.Fingerprint(game.Stack);
        game.CompletedAction = Taken(new PriorityAction.CastSpell(card, []),
            card, StepStateType.PreCombatMain, before);
        game.CompletedAction.StateAfterReversal = before;

        land.Tap();

        Kinds(new ReversedProposalInvariant(), game).Should().BeEmpty();
    }

    [Fact]
    public void AReversedDeclaration_ThatLeftAChange_IsFound()
    {
        var attacker = Put(ZoneType.Battlefield);
        var game = Game(StepStateType.DeclareAttackers);
        var before = game.Fingerprint(game.Stack);
        attacker.Tap();
        game.ReversedDeclarations.Add((_facade.Alice, before, game.Fingerprint(game.Stack)));

        Kinds(new ReversedDeclarationInvariant(), game).Should().Equal("reversed declaration left a change");
    }

    /// <summary>#4608 — the four invariants of structural step 7 (plan,
    /// section 4) are in the set every gate and soak game is checked
    /// against.</summary>
    [Fact]
    public void TheStep7Invariants_RunInEveryGame()
    {
        InvariantCatalog.ForOneGame().Select(i => i.GetType()).Should().Contain(new[]
        {
            typeof(OfferedIsExecutableInvariant),
            typeof(ManaUnitSourceInvariant),
            typeof(ReversedProposalInvariant),
            typeof(ReversedDeclarationInvariant),
            typeof(CombatStateInvariant),
        });
    }

    private sealed class Throws : IInvariant
    {
        public string Rule => "0";
        public string Description => "throws";
        public CheckPoint When => CheckPoint.GameEnd;
        public IEnumerable<Finding> Check(InvariantContext game) => throw new InvalidOperationException("boom");
    }

    [Fact]
    public void AnInvariantThatThrows_IsReported_AndDoesNotReachTheGame()
    {
        var monitor = new InvariantMonitor(new IInvariant[] { new Throws() });
        _ = GameFacade.Create(new GameSetup([new SeatSetup("A", []), new SeatSetup("B", [])], Cards: null,
            new GameOptions { Observers = [monitor] }));

        monitor.GameEnded();

        monitor.Violations.Should().ContainSingle().Which.Key.Should().Be("checker|Throws|InvalidOperationException");
    }
}

/// <summary>#4465 — the random seat answers every prompt itself, and a seed
/// replays its game.</summary>
public class ChaosAgentTests
{
    /// <summary>Prompts whose baseline answer asks one of the agent's
    /// own random prompts (<c>ChooseAsync</c> or <c>ChooseYesNoAsync</c>), so
    /// they are random without an override. A new interface member is overridden
    /// in <see cref="ChaosAgent"/> or, once its baseline answer is read, listed here.</summary>
    private static readonly string[] AnsweredThroughAnotherPrompt =
    {
        "ChooseAndOrderFromHandAsync", "ChooseCardNameAsync", "ChooseClashTopOrBottomAsync",
        "ChooseColorAsync", "ChooseExploreKeepOnTopAsync", "ChooseFromBattlefieldAsync",
        "ChooseFromHandAsync", "ChooseFromRevealedAsync", "ChooseOptionalAsync",
        "ChoosePileAsync", "ChoosePlayerAsync", "ChooseSubsetToSacrificeAsync", "ChooseToPayAsync",
        "ChooseYesNoAsync", "SplitIntoPilesAsync",
    };

    [Fact]
    public void EveryPrompt_IsAnsweredAtRandom_NotByAnInterfaceDefault()
    {
        var map = typeof(ChaosAgent).GetInterfaceMap(typeof(IPlayerAgent));
        var defaults = map.InterfaceMethods.Zip(map.TargetMethods)
            .Where(pair => typeof(Task).IsAssignableFrom(pair.First.ReturnType) && pair.Second.DeclaringType != typeof(ChaosAgent))
            .Select(pair => pair.First.Name)
            .Distinct().Order(StringComparer.Ordinal).ToList();

        defaults.Should().BeEquivalentTo(AnsweredThroughAnotherPrompt);
    }

    [Fact]
    public async Task TheSameSeed_ReplaysTheSameChaosGame()
    {
        foreach (var game in new[]
                 {
                     new GateGame("Yawg", "Burn", 3, "AB"),
                     new GateGame("EldraziRamp", "EldraziTron", 1, "B"),
                 })
        {
            async Task<string> Play()
            {
                var events = new List<string>();
                var r = await FullGameGateRunner.RunAsync(game, 30, TimeSpan.FromMinutes(1),
                    f => f.EventBus.SubscribeAll(e => events.Add(e.GetType().Name)));
                return $"{r.Winner} {r.Turns} {string.Join(",", events)} {string.Join(";", r.Violations)}";
            }

            (await Play()).Should().Be(await Play(), $"{game} must replay");
        }
    }
}
