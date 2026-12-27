using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackingTokenBatchInAGameTests
{
    [Fact]
    public async Task AStackSaveAndAMidBatchReplayKeepTheSamePromptsAndAttacks()
    {
        const int seed = 5084;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribed = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var attacker = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");
        var second = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Hill Giant");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = prompt.AttackOptions is { Count: > 0 }
                ? new DeclareAttackersCommand([new(attacker.InstanceId, live.Bob.Id), new(second.InstanceId, live.Seats[2].Id)])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var onStack = Save(live);
        while (prompt.ChoiceView?.Kind != "PickOne")
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Answer(live, prompts, prompt, Pick(live.Seats[3].Id));
        var midBatch = Save(live);
        Assert.Equal("PickOne", prompt.ChoiceView?.Kind);
        Assert.DoesNotContain(live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);

        var samePrompts = Channel.CreateUnbounded<PromptDto>();
        var branchPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(midBatch, samePrompts);
        using var branch = await Restore(onStack, branchPrompts);
        var branchPrompt = await Current(branchPrompts);
        Assert.IsType<TriggeredAbility>(branch.LiveStack.Top);
        while (branchPrompt.ChoiceView?.Kind != "PickOne")
            branchPrompt = await Answer(branch, branchPrompts, branchPrompt, SnapshotReplayTests.NextCommand(branch, branchPrompt));
        branchPrompt = await Answer(branch, branchPrompts, branchPrompt, Pick(branch.Seats[3].Id));
        var replayPrompt = await Current(samePrompts);
        Assert.Equal(prompt.ChoiceOptions!.Select(option => option.Id), replayPrompt.ChoiceOptions!.Select(option => option.Id));
        Assert.Equal(prompt.ChoiceOptions!.Select(option => option.Id), branchPrompt.ChoiceOptions!.Select(option => option.Id));

        await branch.ConcedeAsync(branch.Bob.Id).WaitAsync(HangGuard.Bound);
        branchPrompt = await Current(branchPrompts);
        Assert.DoesNotContain(branchPrompt.ChoiceOptions!, option => option.Id == branch.Bob.Id);
        var branchAttacks = await Finish(branch, branchPrompts, branchPrompt, branch.Seats[3].Id);
        Assert.Equal(2, branchAttacks.Length);
        Assert.All(branchAttacks, attack => Assert.Equal(branch.Seats[3].Id, attack.DefendingPlayerId));
        Assert.DoesNotContain(live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);

        var liveAttacks = await Finish(live, prompts, prompt, live.Seats[2].Id);
        var restoredAttacks = await Finish(replay, samePrompts, replayPrompt, replay.Seats[2].Id);
        Assert.Equal(liveAttacks, restoredAttacks);
        Assert.Equal(new[] { live.Seats[2].Id, live.Seats[3].Id }.Order(), liveAttacks.Select(a => a.DefendingPlayerId!.Value).Order());
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Rite, "Grizzly Bears", "Hill Giant"]), new Seat(), new Seat(), new Seat()).Facade;
        static ChoiceCommand Pick(Guid target) => new("PickOne", [target]);
        static GameSnapshot Save(GameFacade game) =>
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static async Task<GameFacade> Restore(GameSnapshot save, Channel<PromptDto> stream)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(save, Position,
                game => game.SubscribePrompts(p => stream.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        }

        static async Task<DeclaredAttackerPayload[]> Finish(GameFacade game, Channel<PromptDto> stream, PromptDto next, Guid target)
        {
            await Answer(game, stream, next, Pick(target));
            return game.GetStateFor(game.Alice.Id)!.Attackers!.Where(attack => attack.AttackerIsToken).ToArray();
        }

        static async Task<PromptDto> Current(Channel<PromptDto> stream)
        {
            var current = await Next(stream);
            while (stream.Reader.TryRead(out var newer)) current = newer;
            return current;
        }
    }

    [Fact]
    public async Task AStackForkChoosesItsOwnDefenderUsingItsOwnCombat()
    {
        using var live = Table(4);
        live.Place(live.Alice, Rite);
        var script = live.Script(live.Alice);
        script.QueueAttackers(new CombatPlan([new(Attacker(live), live.Bob)]));
        script.QueueChoice(_ => [live.Bob]);
        SandboxGame? fork = null;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Empty(Tokens(live));
            fork = SandboxGame.From(live.Players, new GameRandom(31), clone =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                if (clone.Id == live.Alice.Id)
                    agent.QueueChoice(options => [options.OfType<Player>().Single(seat => seat.Id == live.Carol.Id)]);
                return agent;
            }, live.Services.Stack, live.Services.TurnState, live.Services.Cards);
            return PriorityAction.Pass;
        });

        await live.RunTurnAsync(live.Alice);

        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        var copiedAlice = fork.State.PlayerFor(live.Alice);
        Assert.DoesNotContain(copiedAlice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(copiedAlice, 2, StepStateType.DeclareAttackers);
            await fork.Driver.PriorityRoundAsync();
        }
        var token = Assert.Single(copiedAlice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
        var attack = Assert.IsType<Attack>(fork.Game.Combat?.AttackOf(token));
        Assert.False(attack.Declared);
        Assert.Equal(live.Carol.Id, attack.Target.DefendingPlayer);
        Assert.Equal(16, live.Bob.LifeTotal);
        Assert.Equal(20, live.Carol.LifeTotal);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
