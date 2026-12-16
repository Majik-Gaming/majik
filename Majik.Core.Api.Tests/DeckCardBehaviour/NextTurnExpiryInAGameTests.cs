using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class NextTurnExpiryInAGameTests
{
    private const string KarnName = "Karn, the Great Creator";
    private const string EquipmentName = "Bonesplitter";

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task KarnsAnimationEndsBeforeHisControllersTurnStarts(int seats)
    {
        CardPlayability.RefusedIn([KarnName, EquipmentName], new EmbeddedCardRepository(), seats).Should().BeEmpty();
        var alice = new Seat(Hand: [KarnName], Battlefield: [EquipmentName, "Wastes", "Wastes", "Wastes", "Wastes"]);
        var t = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat());
        using var facade = t.Facade;
        var karn = (Planeswalker)t.In(t.Alice, ZoneType.Hand, KarnName);
        var equipment = (Permanent)t.In(t.Alice, ZoneType.Battlefield, EquipmentName);
        t.PreferTargets.Add(equipment.InstanceId);
        var starts = new List<bool>();
        var untaps = new List<bool>();
        t.Facade.EventBus.Subscribe<TurnStartedEvent>(_ => starts.Add(equipment.IsEffectivelyCreature()));
        t.Facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.Untap) untaps.Add(equipment.IsEffectivelyCreature());
        });

        var main = new Dictionary<int, bool>();
        t.Observe = _ =>
        {
            if (t.IsMain && t.StackCount == 0)
                main.TryAdd(t.Facade.CurrentTurn, equipment.IsEffectivelyCreature());
        };
        await t.RunAsync(t.InMain(() => LiveTable.Cast(karn), () => Animate(karn)), maxTurns: seats + 1);

        t.Problems.Should().BeEmpty();
        karn.Loyalty.Should().Be(6);
        karn.EffectiveAbilities.OfType<LoyaltyAbility>().Select(a => a.LoyaltyChange).Should().BeEquivalentTo([1, -2]);
        equipment.EffectiveAbilities.OfType<IActivatedAbility>().Should().ContainSingle();
        main[2].Should().BeTrue();
        main[seats + 1].Should().BeFalse();
        var expected = new[] { false }.Concat(Enumerable.Repeat(true, seats - 1)).Append(false);
        starts.Should().Equal(expected);
        untaps.Should().Equal(expected);
    }

    [Fact]
    public async Task CombatRestrictionEndsBeforeItsControllersTurnStartsAtThreeSeats()
    {
        var t = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Hill Giant"]), new Seat());
        using var facade = t.Facade;
        var giant = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Hill Giant");
        var effects = t.Facade.Services.Effects;
        bool Restricted() => effects.HasRestriction(giant, CombatRestriction.CannotAttack);
        var starts = new List<bool>();
        t.Facade.EventBus.Subscribe<TurnStartedEvent>(_ => starts.Add(Restricted()));
        var main = new Dictionary<int, bool>();
        t.Observe = _ =>
        {
            if (t.IsMain && t.StackCount == 0) main.TryAdd(t.Facade.CurrentTurn, Restricted());
        };

        await t.RunAsync(t.InMain(() =>
        {
            effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, giant, t.Alice));
            return null;
        }), maxTurns: 4);

        t.Problems.Should().BeEmpty();
        main[2].Should().BeTrue();
        main[4].Should().BeFalse();
        starts.Should().Equal(false, true, true, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExtraTurnsUseTheAbilityControllersNextActualTurn(bool controllersExtraTurn)
    {
        var t = KarnTable();
        using var facade = t.Facade;
        var karn = (Planeswalker)t.In(t.Alice, ZoneType.Battlefield, KarnName);
        var equipment = Equipment(facade);
        t.PreferTargets.Add(equipment.InstanceId);
        var starts = new List<(Player, bool)>();
        facade.EventBus.Subscribe<TurnStartedEvent>(e => starts.Add((e.Player, equipment.IsEffectivelyCreature())));

        await t.RunAsync(t.InMain(() => Animate(karn), () =>
        {
            facade.Services.ExtraTurns.EnqueueExtraTurn(controllersExtraTurn ? t.Alice : t.Bob);
            return null;
        }), maxTurns: 4);

        t.Problems.Should().BeEmpty();
        if (controllersExtraTurn)
            starts.Should().Equal((t.Alice, false), (t.Alice, false), (t.Bob, false), (t.Alice, false));
        else
            starts.Should().Equal((t.Alice, false), (t.Bob, true), (t.Bob, true), (t.Alice, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true, Skip = "Blocked by Majik-Gaming/majik#5324")]
    public async Task APreventedOrSkippedUntapDoesNotExtendTheAnimation(bool skipStep)
    {
        var hand = skipStep ? new[] { KarnName, "Stasis" } : [KarnName];
        var islands = skipStep ? 6 : 4;
        var t = LiveTable.Create(new Seat(Hand: hand, Battlefield: [EquipmentName, .. Enumerable.Repeat("Island", islands)]), new Seat());
        using var facade = t.Facade;
        var karn = (Planeswalker)t.In(t.Alice, ZoneType.Hand, KarnName);
        var equipment = Equipment(facade);
        t.PreferTargets.Add(equipment.InstanceId);
        var starts = new List<bool>();
        var untapStarted = false;
        var islandsTappedAtUpkeep = false;
        facade.EventBus.Subscribe<TurnStartedEvent>(_ => starts.Add(equipment.IsEffectivelyCreature()));
        facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (facade.CurrentTurn != 3) return;
            if (e.StepType == StepStateType.Untap) untapStarted = true;
            if (e.StepType == StepStateType.Upkeep)
                islandsTappedAtUpkeep = t.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
                    .Count(p => p.Name == "Island" && p.IsTapped) == islands;
        });

        await t.RunAsync(t.InMain(() => LiveTable.Cast(karn), () => Animate(karn), () =>
        {
            if (skipStep) return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Stasis"));
            // The same cap currently used by Stasis. A real skipped step needs #5324.
            UntapStepRestrictions.MarkUntapCountCap(karn, 0, _ => true, () => true);
            return null;
        }), maxTurns: 3);

        t.Problems.Should().BeEmpty();
        untapStarted.Should().Be(!skipStep);
        islandsTappedAtUpkeep.Should().BeTrue();
        starts.Should().Equal(false, true, false);
    }

    [Fact]
    public async Task AStartListenerCreatesARestrictionForTheNextCycleEvenThroughRepeatedCleanup()
    {
        var t = LiveTable.Create(new Seat(Hand: [.. Enumerable.Repeat("Forest", 8)], Battlefield: ["Marauding Mako"]),
            new Seat(Battlefield: ["Hill Giant"]));
        using var facade = t.Facade;
        var giant = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Hill Giant");
        var effects = facade.Services.Effects;
        var starts = new List<(bool Restricted, int Teardowns)>();
        var teardowns = 0;
        var creationTurn = 0;
        var cleanupRounds = 0;
        facade.EventBus.Subscribe<TurnStartedEvent>(e =>
        {
            starts.Add((effects.HasRestriction(giant, CombatRestriction.CannotAttack), teardowns));
            if (e.TurnNumber != 1) return;
            var restriction = RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, giant, t.Alice);
            effects.Register(restriction);
            effects.Register(RuleEffects.WhenItEnds(() => teardowns++).UntilNextTurnOf(t.Alice));
            creationTurn = restriction.CreatedOnTurn;
        });
        facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (facade.CurrentTurn == 1 && e.StepType == StepStateType.Cleanup) cleanupRounds++;
        });

        await t.RunAsync(_ => null, maxTurns: 5);

        t.Problems.Should().BeEmpty();
        cleanupRounds.Should().Be(2);
        creationTurn.Should().Be(1);
        starts.Should().Equal((false, 0), (true, 0), (false, 1), (false, 1), (false, 1));
    }

    [Fact]
    public async Task ADepartedSeatsEffectEndsAtItsWouldBeStartWithoutStartingATurn()
    {
        var t = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Hill Giant"]), new Seat());
        using var facade = t.Facade;
        var giant = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Hill Giant");
        var effects = facade.Services.Effects;
        var starts = new List<(Player, int, bool)>();
        var expiryCount = 0;
        facade.EventBus.Subscribe<TurnStartedEvent>(e =>
        {
            starts.Add((e.Player, e.TurnNumber, effects.HasRestriction(giant, CombatRestriction.CannotAttack)));
            if (e.TurnNumber == 2) _ = facade.Game.ConcedeWhenNextChecked(t.Alice);
        });

        await t.RunAsync(t.InMain(() =>
        {
            var effect = RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, giant, t.Alice);
            effects.Register(effect);
            facade.EventBus.Subscribe<ContinuousEffectRemovedEvent>(e =>
            {
                if (ReferenceEquals(e.Effect, effect)) expiryCount++;
            });
            return null;
        }), maxTurns: 5);

        t.Problems.Should().BeEmpty();
        starts.Should().Equal((t.Alice, 1, false), (t.Bob, 2, true), (t.Carol, 3, true),
            (t.Bob, 4, false), (t.Carol, 5, false));
        expiryCount.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true, Skip = "Blocked by Majik-Gaming/majik#6362")]
    public async Task AChangeOfSourceControllerDoesNotChangeWhoseTurnEndsTheEffect(bool beforeResolution)
    {
        var t = KarnTable();
        using var facade = t.Facade;
        var karn = (Planeswalker)t.In(t.Alice, ZoneType.Battlefield, KarnName);
        var equipment = Equipment(facade);
        t.PreferTargets.Add(equipment.InstanceId);
        var starts = new List<(Player, bool)>();
        facade.EventBus.Subscribe<TurnStartedEvent>(_ => starts.Add((karn.Controller!, equipment.IsEffectivelyCreature())));
        t.Observe = p =>
        {
            if (beforeResolution && t.StackCount == 1 && karn.Controller == t.Alice
                && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                facade.Services.Effects.Register(ControlEffects.Gain(karn, t.Bob));
        };

        await t.RunAsync(t.InMain(() => Animate(karn), () =>
        {
            if (!beforeResolution) facade.Services.Effects.Register(ControlEffects.Gain(karn, t.Bob));
            return null;
        }), maxTurns: 3);

        t.Problems.Should().BeEmpty();
        starts.Should().Equal((t.Alice, false), (t.Bob, true), (t.Bob, false));
    }

    [Fact]
    public async Task ForkAndNestedForkExpireTheirOwnCopyOnceAndKeepTheLiveEffect()
    {
        var t = KarnTable();
        using var facade = t.Facade;
        var karn = (Planeswalker)t.In(t.Alice, ZoneType.Battlefield, KarnName);
        var equipment = Equipment(facade);
        t.PreferTargets.Add(equipment.InstanceId);
        await t.RunAsync(t.InMain(() => Animate(karn)), maxTurns: 1);
        t.Problems.Should().BeEmpty();

        var fork = Copy(facade.Game);
        var nested = Copy(fork.Game);
        var forkedEquipment = (Permanent)fork.State.CardMap[equipment.InstanceId];
        var nestedEquipment = (Permanent)nested.State.CardMap[equipment.InstanceId];
        fork.State.IsComplete.Should().BeTrue();
        nested.State.IsComplete.Should().BeTrue();
        var starts = new List<bool>();
        var removals = new List<ContinuousEffect>();
        nested.Game.Services.EventBus.Subscribe<TurnStartedEvent>(_ => starts.Add(nestedEquipment.IsEffectivelyCreature()));
        nested.Game.Services.EventBus.Subscribe<ContinuousEffectRemovedEvent>(e =>
        {
            if (e.Effect.ExpiresAtControllersNextTurn) removals.Add(e.Effect);
        });

        using (nested.Driver.Open())
            await nested.ResumeAsync(PhaseStateType.PostCombatMain, nested.Game.Players[0], 1, 5);

        starts.Should().Equal(true, false, false, false);
        removals.Should().HaveCount(2).And.OnlyHaveUniqueItems("Karn's type and base P/T effects each expire once");
        forkedEquipment.IsEffectivelyCreature().Should().BeTrue();
        equipment.IsEffectivelyCreature().Should().BeTrue();
        using (fork.Driver.Open()) await fork.Driver.RunTurnAsync(fork.Game.Players[0], 3);
        forkedEquipment.IsEffectivelyCreature().Should().BeFalse();
        equipment.IsEffectivelyCreature().Should().BeTrue();
    }

    [Fact]
    public async Task AnEffectMadeAsAnotherEndsAtTheBoundaryLastsUntilTheNextTurnAfterIt()
    {
        var t = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Hill Giant"]));
        using var facade = t.Facade;
        var giant = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Hill Giant");
        var effects = facade.Services.Effects;
        var starts = new List<bool>();
        var creationTurn = 0;
        facade.EventBus.Subscribe<TurnStartedEvent>(_ =>
            starts.Add(effects.HasRestriction(giant, CombatRestriction.CannotAttack)));

        await t.RunAsync(t.InMain(() =>
        {
            effects.Register(RuleEffects.WhenItEnds(() =>
            {
                var next = RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, giant, t.Alice);
                effects.Register(next);
                creationTurn = next.CreatedOnTurn;
            }).UntilNextTurnOf(t.Alice));
            return null;
        }), maxTurns: 5);

        t.Problems.Should().BeEmpty();
        creationTurn.Should().Be(3, "the turn is stamped before anything ends at its boundary");
        starts.Should().Equal(false, false, true, true, false);
    }

    [Fact]
    public async Task ADuringYourTurnEffectAppliesToTheFirstObserverOfTheTurn()
    {
        // CR 500.1 — an observer runs before every subscriber, the effects service included.
        var t = LiveTable.Create(new Seat(Battlefield: ["Skophos Reaver"]), new Seat());
        using var facade = t.Facade;
        var reaver = (Creature)t.In(t.Alice, ZoneType.Battlefield, "Skophos Reaver");
        var powers = new List<int>();
        facade.EventBus.SubscribeObserver(e =>
        {
            if (e is TurnStartedEvent) powers.Add(reaver.Power);
        });

        await t.RunAsync(_ => null, maxTurns: 3);

        t.Problems.Should().BeEmpty();
        powers.Should().Equal(4, 2, 4);
    }

    [Fact]
    public async Task TheLiveGameAndAForkEndTheSameEffectsInTheSameOrder()
    {
        var t = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Hill Giant", "Grizzly Bears"]));
        using var facade = t.Facade;
        var giant = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Hill Giant");
        var bears = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var effects = facade.Services.Effects;
        SandboxGame? fork = null;
        var live = new List<string>();
        var forked = new List<string>();
        static string Name(ContinuousEffectRemovedEvent e) =>
            $"{e.Effect.Layer} {e.Effect.Timestamp} {e.Effect.SimAnchorPermanent?.Name}";
        facade.EventBus.Subscribe<ContinuousEffectRemovedEvent>(e => live.Add(Name(e)));

        await t.RunAsync(t.InMain(() =>
        {
            effects.Register(PtEffects.PumpUntilNextTurnOf(bears, -1, 0, t.Alice));
            effects.Register(RuleEffects.CantUntilNextTurnOf(CombatRestriction.CannotAttack, giant, t.Alice));
            effects.Register(AbilityEffects.GrantUntilNextTurnOf(giant, t.Alice, "Hexproof"));
            effects.Register(PtEffects.PumpUntilNextTurnOf(giant, -1, 0, t.Bob));
            fork = Copy(facade.Game);
            return null;
        }), maxTurns: 3);
        t.Problems.Should().BeEmpty();
        fork!.Game.Services.EventBus.Subscribe<ContinuousEffectRemovedEvent>(e => forked.Add(Name(e)));
        using (fork.Driver.Open())
            await fork.ResumeAsync(PhaseStateType.PostCombatMain, fork.Game.Players[0], 1, 3);

        live.Should().HaveCount(4);
        live[0].Should().StartWith("PT_Modify").And.EndWith("Hill Giant", "Bob's turn comes first");
        forked.Should().Equal(live);
    }

    [Fact]
    public async Task ReplayOfAResolvedAnimationExpiresAtTheSameStartAndHasTheSamePosition()
    {
        const int seed = 6324;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var t = KarnTable();
        t.KeepOpeningHands = true;
        using var facade = t.Facade;
        var karn = (Planeswalker)t.In(t.Alice, ZoneType.Battlefield, KarnName);
        var equipment = Equipment(facade);
        t.PreferTargets.Add(equipment.InstanceId);
        GameSnapshot? saved = null;
        string? before = null;
        string? after = null;
        void ReadStart(TurnStartedEvent e)
        {
            if (e.TurnNumber == 3) after = Fingerprint(facade);
        }
        facade.EventBus.Subscribe<TurnStartedEvent>(ReadStart);
        t.Observe = p =>
        {
            if (saved is not null || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || !equipment.IsEffectivelyCreature()) return;
            saved = facade.SaveSnapshot();
            before = Fingerprint(facade);
        };
        await t.RunAsync(t.InMain(() => Animate(karn)), maxTurns: 3);
        t.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => KarnTable().Facade).WaitAsync(HangGuard.Bound);
        Equipment(replay).IsEffectivelyCreature().Should().BeTrue();
        Fingerprint(replay).Should().Be(before);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        string? replayed = null;
        bool? animatedAtStart = null;
        replay.EventBus.Subscribe<TurnStartedEvent>(e =>
        {
            if (e.TurnNumber != 3) return;
            animatedAtStart = Equipment(replay).IsEffectivelyCreature();
            replayed = Fingerprint(replay);
        });
        var seat = replay.Seats.Single(p => replay.RemoteAgentOf(p.Id).HasPending).Id;
        GameCommand command = new PassPriorityCommand();
        while (replay.CurrentTurn < 3)
        {
            await replay.SubmitAsync(command with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            seat = prompt.PlayerId;
            command = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([])
                : SnapshotReplayTests.NextCommand(replay, prompt);
        }
        animatedAtStart.Should().BeFalse();
        replayed.Should().NotBeNull().And.Be(after);
    }

    private static LiveTable KarnTable() => LiveTable.Create(new Seat(Battlefield: [KarnName, EquipmentName]), new Seat());

    private static Permanent Equipment(GameFacade game) => game.Alice.Zones.Battlefield.GetCards()
        .OfType<Permanent>().Single(c => c.Name == EquipmentName);

    private static SandboxGame Copy(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(6324),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    private static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);

    private static ActivateLoyaltyAbilityCommand Animate(Planeswalker karn) =>
        new(karn.InstanceId, karn.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1).Id);
}
