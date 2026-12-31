using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CombatDamageReplacementReplayTests
{
    private const int Seed = 737779;

    [Theory]
    [InlineData("Grizzly Bears", false, 20, 13, false, false)]
    [InlineData("Fencing Ace", false, 20, 12, true, false)]
    [InlineData("Fencing Ace", true, 19, 14, false, false)]
    [InlineData("Hill Giant", false, 20, 0, false, true)]
    public async Task AForkAndASaveResumeThePendingCombatDamageStep(
        string source, bool secondStep, int lifeAtQuestion, int finalLife, bool firstStrikePending, bool standing)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribe = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await PlayTo(live, prompts.Reader, p => p.ModeOptions?.Count == 2);
        Assert.Equal(StepStateType.CombatDamage, live.CurrentPhase);
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.Equal(lifeAtQuestion, live.Bob.LifeTotal);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var fork = SandboxGame.From(live.Seats, new GameRandom(Seed), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            if (standing) script.QueueReplacementOrder(1);
            return script;
        },
            liveStack: live.LiveStack, liveTurnState: live.Game.Services.TurnState);
        var copyBob = fork.State.PlayerFor(live.Bob);
        var forkHits = new List<CombatDamageDealtEvent>();
        var forkQuestions = new List<int>();
        fork.Bus.Subscribe<CombatDamageDealtEvent>(forkHits.Add);
        fork.Game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision.Context.Reason == DecisionReason.ReplacementOrder)
                forkQuestions.Add(copyBob.LifeTotal);
        };
        await fork.ResumeAsync(PhaseStateType.Combat, fork.State.PlayerFor(live.Alice), 1, 1,
            within: StepStateType.CombatDamage).WaitAsync(HangGuard.Bound);
        Assert.Equal(firstStrikePending ? [20, 17] : new[] { lifeAtQuestion }, forkQuestions);
        if (standing)
        {
            Assert.Contains(copyBob.LifeTotal, new[] { 14, 16 });
            finalLife = copyBob.LifeTotal == 14 ? 16 : 14;
        }
        else Assert.Equal(finalLife, copyBob.LifeTotal);
        Assert.Equal(lifeAtQuestion, live.Bob.LifeTotal);
        Assert.Equal(firstStrikePending, forkHits[0].IsFirstStrike);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayPrompt;
        do { replayPrompt = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (replayPrompt.ModeOptions?.Count != 2);
        Assert.Equal(prompt.ModeOptions, replayPrompt.ModeOptions);

        (string Source, int Amount, bool FirstStrike)[]? liveHits = null;
        foreach (var (facade, queue, pending) in new[] { (live, prompts, prompt), (replay, replayPrompts, replayPrompt) })
        {
            var hits = new List<CombatDamageDealtEvent>();
            facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
            await Submit(facade, pending, new ChooseModeCommand(0));
            await PlayTo(facade, queue.Reader, p => facade.CurrentPhase == StepStateType.EndOfCombat
                && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
            Assert.Equal(finalLife, facade.Bob.LifeTotal);
            if (!standing) Assert.Equal(forkHits.Select(Hit), hits.Select(Hit));
            else if (liveHits is null) liveHits = hits.Select(Hit).ToArray();
            else Assert.Equal(liveHits, hits.Select(Hit));
        }

        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        GameFacade Position()
        {
            var attackers = new Seat(Battlefield: [source, "Runeclaw Bear"]);
            var facade = standing
                ? LiveTable.Create(attackers,
                    new Seat(Battlefield: ["Sphere of Law"]), new Seat(), new Seat()).Facade
                : LiveTable.Create(attackers, new Seat()).Facade;
            bool Applies(DamageIntent intent) => intent.IsCombatDamage
                && intent.Source is Cards.ICard card && card.Name == source
                && (!secondStep || intent.TargetPlayer is { LifeTotal: < 20 });
            facade.Replacements.Register(new DamageDoubleReplacement(Applies));
            if (!standing) facade.Replacements.Register(new DamageIncreaseReplacement(Applies, 1));
            return facade;
        }

        static (string Source, int Amount, bool FirstStrike) Hit(CombatDamageDealtEvent hit) =>
            (hit.Source.Name, hit.Amount, hit.IsFirstStrike);
    }

    [Fact]
    public async Task AFiniteShieldChoiceSurvivesForkAndSave()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var listen = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var pending = await PlayTo(live, prompts.Reader, IsShare);
        Assert.Equal(live.Bob.Id, pending.PlayerId);
        Assert.Equal(0, pending.MinX);
        Assert.Equal(2, pending.MaxX);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var fork = SandboxGame.From(live.Seats, new GameRandom(Seed), static _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueX(1);
            return script;
        }, liveStack: live.LiveStack, liveTurnState: live.Game.Services.TurnState);
        var copiedBob = fork.State.PlayerFor(live.Bob);
        await fork.ResumeAsync(PhaseStateType.Combat, fork.State.PlayerFor(live.Alice), 1, 1,
            within: StepStateType.CombatDamage).WaitAsync(HangGuard.Bound);
        Assert.Equal(18, copiedBob.LifeTotal);
        Assert.Equal(20, live.Bob.LifeTotal);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (!IsShare(restored));
        Assert.Equal(pending.MinX, restored.MinX);
        Assert.Equal(pending.MaxX, restored.MaxX);

        foreach (var (facade, queue, question) in new[] { (live, prompts, pending), (replay, replayPrompts, restored) })
        {
            await Submit(facade, question, new ChooseXCommand(1));
            await PlayTo(facade, queue.Reader, p => facade.CurrentPhase == StepStateType.EndOfCombat
                && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
            Assert.Equal(18, facade.Bob.LifeTotal);
        }

        static bool IsShare(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseXCommand));

        static GameFacade Position()
        {
            var facade = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]), new Seat()).Facade;
            facade.Replacements.Register(new FiniteDamageShield(facade.Bob, 2));
            return facade;
        }
    }


    /// <summary>CR 510.2, 510.4 — a copy deals what the live game still owes, never what it has dealt: made between the
    /// strikes, at the order of two rules about the lifelink gain (CR 616.1), or in the last round of the step.</summary>
    [Theory]
    [InlineData("Fencing Ace", false)]
    [InlineData("Fencing Ace", true)]
    [InlineData("Grizzly Bears", true)]
    public async Task ACopyMadeAfterDamageIsDealtDoesNotDealItAgain(string other, bool orderTheGain)
    {
        string[] attackers = [other, "Child of Night"];
        var table = LiveTable.Create(new Seat(Battlefield: orderTheGain ? [.. attackers, "Boon Reflection", "Heron of Hope"] : attackers), new Seat());
        using var facade = table.Facade;
        table.Attack.AddRange(attackers.Select(name => table.In(table.Alice, Zones.ZoneType.Battlefield, name).InstanceId));
        var copies = new List<(bool Ordering, int Life)>();
        table.Observe = prompt =>
        {
            if (facade.CurrentPhase != StepStateType.CombatDamage) return;
            var fork = SandboxGame.From(facade.Seats, new GameRandom(Seed), static _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: facade.LiveStack, liveTurnState: facade.Game.Services.TurnState);
            fork.ResumeAsync(PhaseStateType.Combat, fork.State.PlayerFor(table.Alice), 1, 1, within: StepStateType.CombatDamage)
                .WaitAsync(HangGuard.Bound).GetAwaiter().GetResult();
            copies.Add((prompt.ModeOptions?.Count == 2, fork.State.PlayerFor(table.Bob).LifeTotal));
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(16, table.Bob.LifeTotal);
        Assert.Equal(orderTheGain, copies.Any(copy => copy.Ordering));
        Assert.All(copies, copy => Assert.Equal(16, copy.Life));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplacementChoicesUseApnapAndTheOtherDefenderStillTakesDamageAfterAConcession(bool standing)
    {
        var attackers = new Seat(Battlefield: ["Grizzly Bears", "Runeclaw Bear"]);
        var table = standing
            ? LiveTable.Create(attackers,
                new Seat(Battlefield: ["Urza's Armor"]), new Seat(Battlefield: ["Urza's Armor"]), new Seat())
            : LiveTable.Create(attackers, new Seat(), new Seat());
        using var facade = table.Facade;
        table.AttackAnswer = _ => new([
            new(table.In(table.Alice, Zones.ZoneType.Battlefield, "Runeclaw Bear").InstanceId, table.Carol.Id),
            new(table.In(table.Alice, Zones.ZoneType.Battlefield, "Grizzly Bears").InstanceId, table.Bob.Id)]);
        facade.Replacements.Register(new DamageDoubleReplacement(static intent => intent.IsCombatDamage));
        if (!standing) facade.Replacements.Register(new DamageIncreaseReplacement(static intent => intent.IsCombatDamage, 1));
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        var choices = new List<(Guid Seat, int Hits, int CarolLife)>();
        Task? departure = null;
        table.CancelPrompt = p =>
        {
            if (p.ModeOptions?.Count != 2) return false;
            choices.Add((p.PlayerId, hits.Count, table.Carol.LifeTotal));
            if (p.PlayerId != table.Bob.Id || departure is not null) return false;
            departure = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Equal([(table.Bob.Id, 0, 20), (table.Carol.Id, 0, 20)], choices);
        Assert.Same(table.Carol, Assert.Single(hits).TargetPlayer);
        if (standing) Assert.Contains(table.Carol.LifeTotal, new[] { 17, 18 });
        else Assert.Equal(15, table.Carol.LifeTotal);
    }

    private static async Task<PromptDto> PlayTo(GameFacade facade, ChannelReader<PromptDto> queue, Func<PromptDto, bool> stop)
    {
        while (true)
        {
            var read = queue.ReadAsync().AsTask();
            var game = facade.FullGameTask!;
            if (await Task.WhenAny(read, game).WaitAsync(HangGuard.Bound) == game && !read.IsCompleted)
            {
                await game;
                throw new InvalidOperationException("The game ended before the expected combat prompt.");
            }
            var prompt = await read;
            if (stop(prompt)) return prompt;
            GameCommand command = prompt.ModeOptions is { Count: > 0 }
                ? new ChooseModeCommand(0)
                : SnapshotReplayTests.NextCommand(facade, prompt);
            await Submit(facade, prompt, command);
        }
    }

    private static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
