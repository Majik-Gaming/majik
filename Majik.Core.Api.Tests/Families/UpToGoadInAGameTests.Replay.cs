using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Targeting;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class UpToGoadInAGameTests
{
    [Fact]
    public async Task TheSecondAnnouncementReplaysAfterAnAttackedPlayerLeaves()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(7)).WaitAsync(HangGuard.Bound);
        var attacked = 0;
        var offer = await Next(prompts.Reader);
        while (true)
        {
            if (offer.TargetsView is { } targets)
            {
                Assert.Equal((0, attacked), (targets.MinTargets, targets.MaxTargets));
                if (attacked == 2) break;
                await Submit(live, offer, new ChooseTargetsCommand([]));
            }
            else if (offer.AttackOptions is not null)
            {
                var tenor = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Tenor);
                await Submit(live, offer, new DeclareAttackersCommand([new(tenor.InstanceId, live.Seats[++attacked].Id)]));
            }
            else await Submit(live, offer, SnapshotReplayTests.NextCommand(live, offer));
            offer = await Next(prompts.Reader);
        }

        await live.ConcedeAsync(live.Seats[2].Id).WaitAsync(HangGuard.Bound);
        offer = await Next(prompts.Reader);
        Assert.Equal((0, 2), (offer.TargetsView!.MinTargets, offer.TargetsView.MaxTargets));

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.True(replay.Seats[2].HasLost);
        Assert.Equal(JsonSerializer.Serialize(offer.TargetsView), JsonSerializer.Serialize(restored.TargetsView));

        var expected = await AnswerAndResolve(live, offer, prompts.Reader, checkRejections: true);
        Assert.Equal(expected, await AnswerAndResolve(replay, restored, replayPrompts.Reader, checkRejections: false));
    }

    [Fact]
    public async Task ASecondCombatCopyKeepsItsCountAndADifferentControllerGoadsForItself()
    {
        using var game = Table(4);
        var tenor = Put(game, game.Alice, Tenor);
        game.Place(game.Alice, "Brave the Sands");
        var victim = Put(game, game.Bob, "Grizzly Bears");
        var spare = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        Declare(game, (tenor, game.Bob));
        Declare(game, (tenor, game.Carol));
        var script = game.Script(game.Alice);
        script.QueueTargets([]);
        script.QueueTargets([victim]);
        SandboxGame? fork = null;
        SandboxGame? waiting = null;
        var waitingAgent = new ScriptedAgent { PlainAnswers = true };
        game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(declaration =>
        {
            if (!ReferenceEquals(game.Carol, declaration.Combat.DefenderOf(tenor))) return;
            waiting = Fork(game.Game, player => player.Id == game.Alice.Id
                ? waitingAgent : new ScriptedAgent { PlainAnswers = true });
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, view =>
        {
            Assert.Same(game.Carol, CombatStatus.Of(tenor)?.DefenderOf(tenor));
            var stack = game.Services.Stack;
            var original = Assert.IsType<TriggeredAbility>(stack.Top);
            var entry = new StackEntry(original, stack.TopEntryId!.Value);
            var answer = new ScriptedAgent();
            answer.QueueTargets([spare]);
            var copy = OntoTheStack.CopyTriggeredModeAsync(stack, entry, game.Carol, game.Services.EventBus,
                view.AsSeenBy(game.Carol), AgentDecisions.Of(answer)).AsTask().GetAwaiter().GetResult();

            Assert.Equal(0, game.Services.TurnState.OpponentsAttackedThisTurnBy(game.Carol));
            Assert.Equal(2, Assert.Single(copy.EffectiveTargetRequests)!.MaxTargets);
            Assert.Same(spare, Assert.Single(Assert.Single(copy.ChosenTargets)));
            var change = new TargetChange(copy, view);
            Assert.False(change.TryApply([victim, spare]));
            Assert.True(change.TryApply([victim]));
            fork = Fork(game.Game);

            // CR 113.7a: neither the original nor the copy follows the source's new controller.
            tenor.ChangeController(game.Bob);
            return PriorityAction.Pass;
        });

        Task? conceded = null;
        script.QueuePriorityAt(StepStateType.End, _ =>
        {
            conceded = game.Game.ConcedeWhenNextChecked(game.Carol);
            return PriorityAction.Pass;
        });
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(new[] { 1, 2 }, script.TargetRequestsSeen.Select(request => request.MaxTargets));
        Assert.NotNull(waiting);
        Assert.True(waiting.State.IsComplete);
        var waitingTarget = Assert.IsAssignableFrom<Permanent>(waiting.Game.TryGet(spare.Ref));
        waitingAgent.QueueTargets([waitingTarget]);
        using (waiting.Driver.Open())
            await waiting.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(2, Assert.Single(waitingAgent.TargetRequestsSeen).MaxTargets);
        Assert.Equal([game.Alice.Id], waiting.Game.GoaderIdsInTurnOrder(waitingTarget));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(spare));

        Assert.NotNull(fork);
        var nested = Fork(fork.Game);
        foreach (var branch in new[] { fork, nested })
        {
            Assert.Empty(branch.State.StackCopyIssues);
            var copied = Assert.IsType<TriggeredAbility>(branch.Game.Services.Stack.Top);
            var target = Assert.IsAssignableFrom<Permanent>(Assert.Single(Assert.Single(copied.ChosenTargets)));
            Assert.NotSame(victim, target);
            Assert.Null(branch.Game.GoaderIdsInTurnOrder(target));
            using (branch.Driver.Open())
                await branch.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            Assert.Equal([game.Alice.Id, game.Carol.Id], branch.Game.GoaderIdsInTurnOrder(target));
        }
        Assert.Equal([game.Alice.Id, game.Carol.Id], game.Game.GoaderIdsInTurnOrder(victim));

        Assert.NotNull(conceded);
        await conceded.WaitAsync(HangGuard.Bound);
        Assert.True(game.Carol.HasLost);
        var attack = new AttackRequest(game.Bob, [victim], game.Players, game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Equal(4, attack.RequirementsObeyed(victim, game.Players[3]));
        Assert.NotNull(attack.Check(new CombatPlan([new(victim, game.Alice)])));
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(victim, game.Players[3])]));
        await game.PlayOnAsync(game.Bob, turn: 3, lastTurn: 4);
        Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(victim));
        game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
        await game.PlayOnAsync(game.Bob, turn: 5, lastTurn: 6);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(victim));
    }

    private static SandboxGame Fork(Game.Game game, Func<Player, IPlayerAgent>? agentFor = null) =>
        SandboxGame.From(game.Players, new GameRandom(1), agentFor ?? (_ => new ScriptedAgent { PlainAnswers = true }),
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6671));
        var game = LiveTable.Create(new Seat(Battlefield: [Tenor, "Brave the Sands"]),
            new Seat(Battlefield: ["Grizzly Bears", "Colossal Dreadmaw", "Hill Giant"]), new Seat(), new Seat()).Facade;
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        return game;
    }

    private static async Task<bool[]> AnswerAndResolve(GameFacade game, PromptDto offer, ChannelReader<PromptDto> prompts,
        bool checkRejections)
    {
        var candidates = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().ToArray();
        var ids = candidates.Select(card => card.InstanceId).ToArray();
        if (checkRejections)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(game, offer, new ChooseTargetsCommand(ids)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(game, offer, new ChooseTargetsCommand([ids[0], ids[0]])));
        }
        await Submit(game, offer, new ChooseTargetsCommand(ids[..2]));
        var priority = await Next(prompts);
        var firing = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        Assert.Equal(2, Assert.Single(firing.EffectiveTargetRequests)!.MaxTargets);
        while (game.CurrentPhase == StepStateType.DeclareAttackers)
        {
            await Submit(game, priority, new PassPriorityCommand());
            priority = await Next(prompts);
        }
        var goaded = candidates.Select(candidate => game.Game.IsGoadedBy(game.Alice, candidate)).ToArray();
        Assert.Equal([true, true, false], goaded);
        return goaded;
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
