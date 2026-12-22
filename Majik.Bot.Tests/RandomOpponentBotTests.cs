using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>"Choose an opponent at random. This creature attacks that player" with the live bots (CR 508.1d, 608.2d).</summary>
public sealed class RandomOpponentBotTests
{
    private const string Ruhan = "Ruhan of the Fomori";

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, deck, dave: seats == 4 ? deck : null);
    }

    private static List<Player> Named(TestGame game, Permanent source) => game.Players
        .Where(player => game.Services.Effects.DirectedAttacksObeyed(source, player) > 0).ToList();

    [Theory]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotAttacksTheOpponentChosen(int seats, bool search)
    {
        using var game = Table(seats);
        var ruhan = (Creature)game.Place(game.Alice, Ruhan);
        ruhan.ClearSummoningSickness();
        var config = search
            ? new BotConfig("Burn", Strategy: "mcts", MaxMctsIterations: 16)
            : new BotConfig("Burn");
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, config));
        var chosen = new List<Player>();
        game.Services.EventBus.Subscribe<Majik.Core.Events.StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.DeclareAttackers) chosen.AddRange(Named(game, ruhan));
        });
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        attacks.Should().ContainSingle().Which.DefendingPlayerOrPlaneswalker
            .Should().BeSameAs(chosen.Should().ContainSingle().Which);
    }

    /// <summary>The attack search resumes a copy in the combat phase. The beginning of combat step has happened, so the
    /// ability does not trigger again there and the copy has the one requirement the live game has.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheSearchCopyDoesNotChooseASecondOpponent(int seats)
    {
        for (var seed = 1; seed <= 4; seed++)
        {
            using var game = Table(seats);
            var ruhan = (Creature)game.Place(game.Alice, Ruhan);
            ruhan.ClearSummoningSickness();
            game.SetTurn(game.Alice);
            await game.BeginStepAsync(StepStateType.BeginningOfCombat);
            var live = Assert.Single(Named(game, ruhan));
            var next = game.Players[0];
            var sim = new EngineSimulator(ArchetypeWeights.ForArchetype("Burn"));
            var root = SimState.Capture(game.Players, game.Alice, turnNumber: seed, phase: PhaseStateType.Combat,
                searchedSeat: game.Alice, step: StepStateType.BeginningOfCombat);

            var (decision, sandbox) = sim.AdvanceWithSandbox(root, []);

            decision.Kind.Should().Be(SimDecisionKind.DeclareAttackers);
            var copy = (Permanent)sandbox.State.CardMap[ruhan.InstanceId];
            var named = sandbox.Game.Players
                .SelectMany(player => Enumerable.Repeat(player.Id,
                    sandbox.Game.Services.Effects.DirectedAttacksObeyed(copy, player)));
            named.Should().Equal([live.Id], next.Name);
        }
    }

    /// <summary>A copy taken while the ability waits or is on the stack has that firing: it chooses once.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyTakenBeforeTheAbilityResolvesChoosesOnce(bool stacked)
    {
        using var game = Table(4);
        var ruhan = Begin(game, Ruhan, stacked);

        var (decision, sandbox) = Search(game, PhaseStateType.Combat);

        decision.Kind.Should().Be(SimDecisionKind.DeclareAttackers);
        var copy = (Permanent)sandbox.State.CardMap[ruhan.InstanceId];
        sandbox.Game.Players.Sum(player => sandbox.Game.Services.Effects.DirectedAttacksObeyed(copy, player)).Should().Be(1);
    }

    /// <summary>A trigger the copy cannot carry is still to come in the game, so it must happen in the copy too.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATriggerTheCopyCouldNotCarryStillHappensThere(bool stacked)
    {
        using var game = Table(3);
        Begin(game, "Legion Warboss", stacked);
        var triggered = 0;

        var (_, sandbox) = Search(game, PhaseStateType.Combat, copy =>
            copy.Bus.Subscribe<TriggeredAbilityTriggeredEvent>(_ => triggered++));

        sandbox.State.IsComplete.Should().BeFalse("the copy names what it left out");
        triggered.Should().Be(1);
    }

    /// <summary>The phase the copy resumes is not begun again; one still to come is (CR 500.8, 507.2).</summary>
    [Theory]
    [InlineData(PhaseStateType.Combat, 0, 0)]
    [InlineData(PhaseStateType.Combat, 1, 1)]
    [InlineData(PhaseStateType.PreCombatMain, 0, 1)]
    [InlineData(PhaseStateType.PreCombatMain, 1, 2)]
    public async Task EachCombatStillToComeBeginsOnceInTheCopy(PhaseStateType phase, int extra, int begins)
    {
        using var game = Table(3);
        var ruhan = (Creature)game.Place(game.Alice, Ruhan);
        ruhan.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        for (var i = 0; i < extra; i++) game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        if (phase == PhaseStateType.Combat) await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var fork = SandboxGame.From(game.Players, new GameRandom(3), player => new BotPlayerAgent(player, new BotConfig("Burn")),
            cardRepo: game.Services.Cards);
        var copy = (Permanent)fork.State.CardMap[ruhan.InstanceId];
        var triggered = 0;
        var required = new List<int>();
        fork.Bus.Subscribe<TriggeredAbilityTriggeredEvent>(_ => triggered++);
        fork.Bus.Subscribe<Majik.Core.Events.StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.DeclareAttackers)
                required.Add(fork.Game.Players.Sum(player => fork.Game.Services.Effects.DirectedAttacksObeyed(copy, player)));
        });

        await fork.ResumeAsync(phase, fork.State.PlayerFor(game.Alice), turnNumber: 1, maxTurns: 1,
            within: phase == PhaseStateType.Combat ? StepStateType.BeginningOfCombat : null);

        triggered.Should().Be(begins);
        required.Should().Equal(Enumerable.Repeat(1, extra + 1));
    }

    private static Creature Begin(TestGame game, string name, bool stacked)
    {
        var source = (Creature)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        game.Services.EventBus.Publish(new Majik.Core.Events.StepStartedEvent(StepStateType.BeginningOfCombat, game.Alice));
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        return source;
    }

    private static (SimDecision Decision, SandboxGame Sandbox) Search(TestGame game, PhaseStateType phase,
        Action<SandboxGame>? built = null) =>
        new EngineSimulator(ArchetypeWeights.ForArchetype("Burn")).AdvanceWithSandbox(
            SimState.Capture(game.Players, game.Alice, turnNumber: 1, phase: phase, searchedSeat: game.Alice,
                step: StepStateType.BeginningOfCombat), [], built);
}
