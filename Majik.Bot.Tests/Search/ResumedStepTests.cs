using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Counters;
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

namespace Majik.Bot.Tests.Search;

/// <summary>
/// A search copy made inside a step is in that step: its turn-based actions (a Saga's lore counter, the draw,
/// a declaration) happened and it began once (CR 500, 703, 715.3c). Each copy here is taken from a game being
/// played, at the decision the live bot would search from.
/// </summary>
public sealed class ResumedStepTests
{
    private const string Saga = "History of Benalia";

    /// <summary>Passes, attacks only when told to, and reports each priority window it is given.</summary>
    private sealed class Seat : StubAgent, IPlayerAgent
    {
        public Action<GameContext>? Window;
        public bool Attacks;
        public IPlayerAgent? Declarer;
        public Action<GameContext>? Declaration;

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct = default)
        {
            Window?.Invoke(ctx);
            return Task.FromResult(PriorityAction.Pass);
        }

        public Task<CombatPlan> DeclareAttackersAsync(GameContext ctx, IReadOnlyList<Permanent> eligible, CancellationToken ct = default)
        {
            Declaration?.Invoke(ctx);
            return Declarer?.DeclareAttackersAsync(ctx, eligible, ct) ?? Task.FromResult(Attacks && eligible.Count > 0
                ? new CombatPlan(eligible.Select(c => new AttackerDeclaration(c, ctx.AllPlayers.First(p => p != ctx.Self))).ToList())
                : CombatPlan.None);
        }

        public Task<BlockPlan> DeclareBlockersAsync(GameContext ctx, IReadOnlyList<Permanent> attackers,
            IReadOnlyList<Permanent> eligible, CancellationToken ct = default) => Task.FromResult(BlockPlan.None);

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext ctx, TargetRequest request, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<object>>(request.LegalCandidates.Take(request.MinTargets).ToList());

        public Task<IReadOnlyList<Majik.Core.Abilities.ITriggeredAbility>> OrderTriggersAsync(GameContext ctx,
            IReadOnlyList<Majik.Core.Abilities.ITriggeredAbility> mine, CancellationToken ct = default) => Task.FromResult(mine);
    }

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray());
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Dictionary<Player, Seat> SeatEveryone(TestGame game)
    {
        var seats = game.Players.ToDictionary(p => p, _ => new Seat());
        foreach (var (player, seat) in seats) game.SetAgent(player, seat);
        return seats;
    }

    /// <summary>The root a live bot captures at this window.</summary>
    private static SimState Root(GameContext ctx, Player searched) => SimState.Capture(
        ctx.AllPlayers, ctx.ActivePlayer, ctx.TurnNumber, ctx.CurrentPhase!.Value.ToPhaseStateType(), searched,
        step: ctx.CurrentPhase);

    private static Task<GameDriver.GameResult> Resume(SandboxGame fork, GameContext ctx) => fork.ResumeAsync(
        ctx.CurrentPhase!.Value.ToPhaseStateType(), fork.State.PlayerFor(ctx.ActivePlayer), ctx.TurnNumber, ctx.TurnNumber,
        within: ctx.CurrentPhase);

    private static int Lore(ICard card) => ((Permanent)card).Counters.Count(CounterType.Lore);

    private static EngineSimulator Sim() => new(ArchetypeWeights.ForArchetype("Burn"));

    public static TheoryData<int, StepStateType, bool> Roots()
    {
        var data = new TheoryData<int, StepStateType, bool>();
        foreach (var seats in new[] { 2, 4 })
            foreach (var step in new[]
            {
                StepStateType.Upkeep, StepStateType.Draw, StepStateType.PreCombatMain, StepStateType.BeginningOfCombat,
                StepStateType.EndOfCombat, StepStateType.PostCombatMain, StepStateType.End,
            })
            {
                data.Add(seats, step, true);
                data.Add(seats, step, false);
            }
        return data;
    }

    /// <summary>The copy's first decision is in the step it was made in: nothing has begun again and no Saga has
    /// advanced; upkeep and draw roots still reach the main phase once, with its lore counter.</summary>
    [Theory]
    [MemberData(nameof(Roots))]
    public async Task TheCopyIsInTheStepItWasMadeIn(int seats, StepStateType step, bool searchersTurn)
    {
        using var game = Table(seats);
        var active = searchersTurn ? game.Alice : game.Bob;
        var saga = game.Place(active, Saga);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var agents = SeatEveryone(game);
        var probed = false;
        (int Live, int Copy, List<StepStateType> Announced, int LiveLibrary, int CopyLibrary) first = default;
        (int Copy, List<StepStateType> Announced, int Library) main = default;
        agents[game.Alice].Window = ctx =>
        {
            if (probed || ctx.TurnNumber != 3 || ctx.CurrentPhase != step) return;
            probed = true;
            var announced = new List<StepStateType>();
            void Watch(SandboxGame copy) => copy.Bus.Subscribe<StepStartedEvent>(e => announced.Add(e.StepType));
            var (decision, sandbox) = Sim().AdvanceWithSandbox(Root(ctx, game.Alice), [], Watch);
            var mine = sandbox.State.CardMap[saga.InstanceId];
            var library = sandbox.State.Players.Single(p => p.Id == active.Id).Zones.Library.GetCards().Count();
            first = (Lore(saga), Lore(mine), [.. announced], active.Zones.Library.GetCards().Count(), library);
            if (step is not (StepStateType.Upkeep or StepStateType.Draw)) return;

            var path = new List<SimMove>();
            while (!announced.Contains(StepStateType.PreCombatMain) && !decision.IsTerminal)
            {
                path.Add(decision.LegalMoves.First(m => m.IsPass));
                announced.Clear();
                (decision, sandbox) = Sim().AdvanceWithSandbox(Root(ctx, game.Alice), path, Watch);
            }
            main = (Lore(sandbox.State.CardMap[saga.InstanceId]), [.. announced],
                sandbox.State.Players.Single(p => p.Id == active.Id).Zones.Library.GetCards().Count());
        };

        // Turn 2 is the Saga's controller's and turn 3 the probed one, so the order of seats puts them there.
        var starting = searchersTurn ? game.Players[^1] : game.Alice;
        await game.PlayOnAsync(starting, turn: 2, lastTurn: 3);

        probed.Should().BeTrue();
        first.Announced.Should().BeEmpty();
        first.Copy.Should().Be(first.Live);
        first.CopyLibrary.Should().Be(first.LiveLibrary);
        if (step is not (StepStateType.Upkeep or StepStateType.Draw)) return;
        main.Announced.Should().Equal(step == StepStateType.Upkeep
            ? [StepStateType.Draw, StepStateType.PreCombatMain] : [StepStateType.PreCombatMain]);
        main.Copy.Should().Be(first.Live + 1);
        main.Library.Should().Be(first.LiveLibrary - (step == StepStateType.Upkeep ? 1 : 0));
    }

    /// <summary>Played out to the end of the turn, a copy begins exactly the steps the game goes on to begin,
    /// with extra combats and extra main phases still owed (CR 500.8).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyBeginsWhatTheGameStillBegins(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, Saga);
        // Nine cards and a discard trigger, for a cleanup step with priority (CR 514.3a).
        for (var i = 0; i < 9; i++) game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Place(game.Alice, "Glint-Horn Buccaneer");
        var agents = SeatEveryone(game);
        var live = new List<StepStateType>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => live.Add(e.StepType));
        var copies = new List<(StepStateType Step, int LiveAt, List<StepStateType> Copy, Task Run)>();
        agents[game.Alice].Window = ctx =>
        {
            var fork = SandboxGame.From(ctx.AllPlayers, new GameRandom(3), _ => new Seat(), cardRepo: game.Services.Cards);
            var announced = new List<StepStateType>();
            fork.Bus.Subscribe<StepStartedEvent>(e => announced.Add(e.StepType));
            var at = live.Count;
            var run = Task.Run(() => Resume(fork, ctx));
            run.GetAwaiter().GetResult();
            copies.Add((ctx.CurrentPhase!.Value, at, announced, run));
        };
        game.Services.Registries.AdditionalCombats.EnqueueAdditional(followedByMainPhase: true);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        copies.Select(c => c.Step).Should().Contain(
            [StepStateType.PreCombatMain, StepStateType.BeginningOfCombat, StepStateType.EndOfCombat, StepStateType.PostCombatMain,
             StepStateType.End, StepStateType.Cleanup]);
        foreach (var (step, at, copy, _) in copies)
            copy.Should().Equal(live.Skip(at), "rooted in {0} after {1} steps", step, at);
    }

    /// <summary>A copy made after the attack or the blocks does not declare them again (CR 508.1, 509.1).</summary>
    [Theory]
    [InlineData(2, StepStateType.DeclareAttackers)]
    [InlineData(2, StepStateType.DeclareBlockers)]
    [InlineData(2, StepStateType.CombatDamage)]
    [InlineData(4, StepStateType.DeclareAttackers)]
    [InlineData(4, StepStateType.DeclareBlockers)]
    // CR 511.1 — the end of combat step has priority with nothing on the stack.
    [InlineData(2, StepStateType.EndOfCombat)]
    [InlineData(4, StepStateType.EndOfCombat)]
    // CR 510.4 — both damage steps are still to come before the damage, and neither after the last of them.
    [InlineData(2, StepStateType.DeclareAttackers, "Boros Swiftblade")]
    [InlineData(2, StepStateType.DeclareBlockers, "Boros Swiftblade")]
    [InlineData(2, StepStateType.CombatDamage, "Boros Swiftblade")]
    public async Task TheCopyGoesOnWithTheCombatItWasMadeIn(int seats, StepStateType step, string creature = "Goblin Guide")
    {
        using var game = Table(seats);
        // "Whenever this creature attacks" and "at end of combat" triggers would show a repeat.
        var attacker = (Creature)game.Place(game.Alice, creature);
        attacker.ClearSummoningSickness();
        game.Place(game.Alice, "Mountain");
        var agents = SeatEveryone(game);
        agents[game.Alice].Attacks = true;
        var live = new List<StepStateType>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => live.Add(e.StepType));
        (int At, List<StepStateType> Steps, int Attacks, int[] Life)? copy = null;
        agents[game.Alice].Window = ctx =>
        {
            // Between the damage steps the bot does not search (SearchStrategy.PickPriorityAction).
            if (copy is not null || ctx.CurrentPhase != step) return;
            if (step == StepStateType.CombatDamage && ctx.Combat?.CombatDamageDealt == false) return;
            var fork = SandboxGame.From(ctx.AllPlayers, new GameRandom(3), _ => new Seat(), cardRepo: game.Services.Cards);
            var announced = new List<StepStateType>();
            var attacks = 0;
            fork.Bus.Subscribe<StepStartedEvent>(e => announced.Add(e.StepType));
            fork.Bus.Subscribe<Majik.Core.Domain.DomainEvents.CreatureAttacksEvent>(_ => attacks++);
            var at = live.Count;
            Task.Run(() => Resume(fork, ctx)).GetAwaiter().GetResult();
            copy = (at, announced, attacks, fork.State.Players.Select(p => p.LifeTotal).ToArray());
        };
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        copy.Should().NotBeNull();
        copy!.Value.Steps.Should().Equal(live.Skip(copy.Value.At));
        copy.Value.Attacks.Should().Be(0);
        copy.Value.Life.Should().Equal(game.Players.Select(p => p.LifeTotal));
    }

    /// <summary>The attack search's root: the declare attackers step has begun and the copy asks for the
    /// declaration in it (CR 508.1).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyMadeAtTheDeclarationAsksForItInThatStep(int seats)
    {
        using var game = Table(seats);
        var attacker = (Creature)game.Place(game.Alice, "Goblin Guide");
        attacker.ClearSummoningSickness();
        var agents = SeatEveryone(game);
        (SimDecisionKind Kind, List<StepStateType> Announced)? copy = null;
        agents[game.Alice].Declaration = ctx =>
        {
            var announced = new List<StepStateType>();
            var root = SimState.Capture(ctx.AllPlayers, ctx.ActivePlayer, ctx.TurnNumber, PhaseStateType.Combat, game.Alice,
                step: ctx.CurrentPhase, declaring: true);
            var (decision, _) = Sim().AdvanceWithSandbox(root, [],
                fork => fork.Bus.Subscribe<StepStartedEvent>(e => announced.Add(e.StepType)));
            copy = (decision.Kind, announced);
        };

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        copy.Should().NotBeNull();
        copy!.Value.Kind.Should().Be(SimDecisionKind.DeclareAttackers);
        copy.Value.Announced.Should().BeEmpty();
    }

    /// <summary>A trigger the copy could not carry happens there once; the ones it carried are not repeated (CR 603.2b).</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ATriggerLeftOutHappensOnceAndCarriedOnesDoNotRepeat(int seats)
    {
        using var game = seats == 4 ? Table(4) : new TestGame(
            new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray()),
            new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray()),
            new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray()));
        var warboss = (Creature)game.Place(game.Alice, "Legion Warboss");
        var ruhan = (Creature)game.Place(game.Alice, "Ruhan of the Fomori");
        warboss.ClearSummoningSickness();
        ruhan.ClearSummoningSickness();
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var agents = SeatEveryone(game);
        BotPlayerAgent Bot(Player player) => new(player, new BotConfig("Burn"));
        agents[game.Alice].Declarer = Bot(game.Alice);
        var probed = false;
        (int Tokens, int Required, int Triggered) copy = default;
        agents[game.Alice].Window = ctx =>
        {
            if (probed || ctx.CurrentPhase != StepStateType.BeginningOfCombat) return;
            probed = true;
            var fork = SandboxGame.From(ctx.AllPlayers, new GameRandom(3), p => new Seat { Declarer = Bot(p) },
                cardRepo: game.Services.Cards);
            var mine = (Permanent)fork.State.CardMap[ruhan.InstanceId];
            var triggered = 0;
            var required = 0;
            var declaring = false;
            // Only what triggers in the beginning of combat step: Legion Warboss also has mentor.
            fork.Bus.Subscribe<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>(_ => triggered += declaring ? 0 : 1);
            fork.Bus.Subscribe<StepStartedEvent>(e =>
            {
                if (e.StepType != StepStateType.DeclareAttackers) return;
                declaring = true;
                required = fork.Game.Players.Sum(p => fork.Game.Services.Effects.DirectedAttacksObeyed(mine, p));
            });
            Task.Run(() => Resume(fork, ctx)).GetAwaiter().GetResult();
            copy = (fork.State.Players[0].Zones.Battlefield.GetCards().Count(c => c.Name.Contains("Goblin") && c.Name != "Legion Warboss"),
                required, triggered);
        };

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        probed.Should().BeTrue();
        copy.Should().Be((1, 1, 1));
    }

    /// <summary>A tree node cached in a main phase and resumed is in that phase.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACachedNodeResumedDoesNotBeginItsStepAgain(int seats)
    {
        using var game = Table(seats);
        var saga = game.Place(game.Alice, Saga);
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var agents = SeatEveryone(game);
        var probed = false;
        var lore = new List<int>();
        var live = 0;
        agents[game.Alice].Window = ctx =>
        {
            if (probed || ctx.CurrentPhase != StepStateType.PreCombatMain) return;
            probed = true;
            live = Lore(saga);
            var root = Root(ctx, game.Alice);
            var sim = Sim();
            var (decision, node) = sim.AdvanceFrom(EngineSimulator.ResolveCloneSource(root), ResumeCtx.ForRoot(root), [], game.Alice.Id);
            var land = decision.LegalMoves.First(m => m.Key == "Land:Mountain");
            var (_, child) = sim.AdvanceFrom(EngineSimulator.ResolveCloneSource(root), ResumeCtx.ForRoot(root), [land], game.Alice.Id);
            var (_, grandchild) = sim.AdvanceFrom(child!.Players, child.Ctx, [], game.Alice.Id);
            foreach (var snapshot in new[] { node!, child, grandchild! })
                lore.Add(Lore(snapshot.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).Single(c => c.InstanceId == saga.InstanceId)));
        };

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        lore.Should().Equal(live, live, live);
    }

    /// <summary>A copy made in the end of combat step, at the round an "at end of combat" ability gives (CR 511.1),
    /// neither fights again nor begins that step again.</summary>
    [Fact]
    public async Task TheCopyMadeAtTheEndOfCombatGoesOnFromThere()
    {
        using var game = Table(2);
        ((Creature)game.Place(game.Alice, "Geist of Saint Traft")).ClearSummoningSickness();
        var agents = SeatEveryone(game);
        agents[game.Alice].Attacks = true;
        var live = new List<StepStateType>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e => live.Add(e.StepType));
        (int At, List<StepStateType> Steps, int BobsLife, int BobsLifeLive)? copy = null;
        agents[game.Alice].Window = ctx =>
        {
            if (copy is not null || ctx.CurrentPhase != StepStateType.EndOfCombat) return;
            var fork = SandboxGame.From(ctx.AllPlayers, new GameRandom(3), _ => new Seat { Attacks = true }, cardRepo: game.Services.Cards);
            var announced = new List<StepStateType>();
            fork.Bus.Subscribe<StepStartedEvent>(e => announced.Add(e.StepType));
            var at = live.Count;
            Task.Run(() => Resume(fork, ctx)).GetAwaiter().GetResult();
            copy = (at, announced, fork.State.PlayerFor(game.Bob).LifeTotal, game.Bob.LifeTotal);
        };

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        copy.Should().NotBeNull();
        copy!.Value.BobsLifeLive.Should().BeLessThan(20);
        copy.Value.BobsLife.Should().Be(copy.Value.BobsLifeLive);
        copy.Value.Steps.Should().Equal(live.Skip(copy.Value.At));
    }

    /// <summary>The upkeep's copy draws the turn's card, but from the cards the library may hold, not the one the live
    /// library has on top (CR 401.2): two games that differ only in that order give the same copy.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheUpkeepCopyDoesNotShowTheNextCard(bool searchersTurn)
    {
        string[] names = ["Forest", "Grizzly Bears", "Giant Growth", "Llanowar Elves", "Swamp", "Lightning Bolt", "Plains", "Island"];
        var drawn = new List<(string Direct, string Cached, string Resumed)>();
        foreach (var deck in new[] { names, names.Reverse().ToArray() })
        {
            using var game = new TestGame(new TestSeat(Deck: deck), new TestSeat(Deck: deck));
            game.Place(game.Alice, "Mountain");
            game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
            var active = searchersTurn ? game.Alice : game.Bob;
            var agents = SeatEveryone(game);
            var probed = false;
            agents[game.Alice].Window = ctx =>
            {
                if (probed || ctx.TurnNumber != 3 || ctx.CurrentPhase != StepStateType.Upkeep) return;
                probed = true;
                string Drawn(IReadOnlyList<Player> players)
                {
                    var before = active.Zones.Hand.GetCards().Select(c => c.InstanceId).ToHashSet();
                    return players.Single(p => p.Id == active.Id).Zones.Hand.GetCards().Single(c => !before.Contains(c.InstanceId)).Name;
                }
                var root = Root(ctx, game.Alice);
                var sim = Sim();
                var (decision, _) = sim.AdvanceWithSandbox(root, []);
                var pass = decision.LegalMoves.First(m => m.IsPass);
                var direct = sim.AdvanceWithSandbox(root, [pass]).Sandbox;
                var (_, node) = sim.AdvanceFrom(EngineSimulator.ResolveCloneSource(root), ResumeCtx.ForRoot(root), [], game.Alice.Id);
                var (_, atRoot) = sim.AdvanceFrom(EngineSimulator.ResolveCloneSource(root), ResumeCtx.ForRoot(root), [pass], game.Alice.Id);
                var (_, again) = sim.AdvanceFrom(node!.Players, node.Ctx, [pass], game.Alice.Id);
                drawn.Add((Drawn(direct.State.Players), Drawn(atRoot!.Players), Drawn(again!.Players)));
            };
            await game.PlayOnAsync(searchersTurn ? game.Bob : game.Alice, turn: 2, lastTurn: 3);
            probed.Should().BeTrue();
        }

        drawn[0].Should().Be(drawn[1]);
        drawn[0].Cached.Should().Be(drawn[0].Direct);
        drawn[0].Resumed.Should().Be(drawn[0].Direct);
    }

    /// <summary>A node cached in any step and resumed again and again stays in that step (CR 500, 703).</summary>
    [Theory]
    [InlineData(StepStateType.Upkeep)]
    [InlineData(StepStateType.Draw)]
    [InlineData(StepStateType.PostCombatMain)]
    [InlineData(StepStateType.End)]
    public async Task ANodeCachedInAnyStepIsResumedInItRepeatedly(StepStateType step)
    {
        using var game = Table(2);
        var saga = game.Place(game.Alice, Saga);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var agents = SeatEveryone(game);
        var seen = new List<(StepStateType?, int Lore, int Library)>();
        (StepStateType?, int, int) live = default;
        agents[game.Alice].Window = ctx =>
        {
            if (seen.Count > 0 || ctx.TurnNumber != 3 || ctx.CurrentPhase != step) return;
            live = (step, Lore(saga), game.Alice.Zones.Library.GetCards().Count());
            var root = Root(ctx, game.Alice);
            var (players, at) = (EngineSimulator.ResolveCloneSource(root), ResumeCtx.ForRoot(root));
            for (var i = 0; i < 4; i++)
            {
                var (_, node) = Sim().AdvanceFrom(players, at, [], game.Alice.Id);
                (players, at) = (node!.Players, node.Ctx);
                var alice = players.Single(p => p.Id == game.Alice.Id);
                seen.Add((at.Step, Lore(alice.Zones.Battlefield.GetCards().Single(c => c.InstanceId == saga.InstanceId)),
                    alice.Zones.Library.GetCards().Count()));
            }
        };

        await game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 3);

        seen.Should().Equal(live, live, live, live);
    }

    /// <summary>A whole game of searching bots with a Saga: it advances once a turn and finishes.</summary>
    [Fact]
    public async Task SearchingBotsPlayAGameWithASaga()
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Plains", 8).ToArray());
        using var game = new TestGame(deck, deck);
        var saga = game.Place(game.Alice, Saga);
        game.Place(game.Alice, "Plains");
        foreach (var player in game.Players)
            game.SetAgent(player, new BotPlayerAgent(player, new BotConfig("Burn", Strategy: "mcts", MaxMctsIterations: 8)));
        var chapters = new List<int>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.PreCombatMain && e.Player == game.Alice && saga.Zone == ZoneType.Battlefield)
                chapters.Add(Lore(saga));
        });

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 8);

        saga.Zone.Should().Be(ZoneType.Graveyard);
        // Placed with no lore counter: each of the controller's main phases adds one until the last chapter.
        chapters.Should().Equal(0, 1, 2);
    }
}
