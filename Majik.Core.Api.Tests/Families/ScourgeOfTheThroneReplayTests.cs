using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ScourgeOfTheThroneReplayTests
{
    private const string Scourge = "Scourge of the Throne";
    private const int Seed = 349159574;

    [Fact]
    public async Task ReplayingBothAttackFiringsRestoresOneExtraCombatAndTheSameDamage()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var liveSteps = new List<StepStateType>();
        live.EventBus.Subscribe<StepStartedEvent>(step => liveSteps.Add(step.StepType));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));

        var offer = await Next(prompts.Reader);
        while (live.CurrentPhase != StepStateType.DeclareAttackers || live.LiveStack.Count != 2)
        {
            await Submit(live, offer);
            offer = await Next(prompts.Reader);
        }

        var expectedFirings = Firings(live);
        Assert.Equal(2, expectedFirings.Length);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var replaySteps = new List<StepStateType>();
        using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
        {
            facade.EventBus.Subscribe<StepStartedEvent>(step => replaySteps.Add(step.StepType));
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var next)) restored = next;

        Assert.Equal(expectedFirings, Firings(replay));
        Assert.Equal(offer.ExpectedKinds, restored.ExpectedKinds);
        await ToPostCombatMain(live, prompts.Reader, offer);
        await ToPostCombatMain(replay, replayPrompts.Reader, restored);

        Assert.Equal(liveSteps, replaySteps);
        Assert.Equal(2, replaySteps.Count(step => step == StepStateType.BeginningOfCombat));
        Assert.Single(replaySteps, step => step == StepStateType.PostCombatMain);
        Assert.Equal(1, Dragon(replay).Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(8, replay.Bob.LifeTotal);
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static async Task ToPostCombatMain(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto offer)
    {
        while (game.CurrentPhase != StepStateType.PostCombatMain)
        {
            await Submit(game, offer);
            offer = await Next(prompts);
        }
    }

    private static Task Submit(GameFacade game, PromptDto offer)
    {
        var command = offer.AttackOptions is null ? SnapshotReplayTests.NextCommand(game, offer)
            : new DeclareAttackersCommand([new(Dragon(game).InstanceId, game.Bob.Id)]);
        return game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
    }

    private static (Guid Id, ObjectRef? Source, Guid Controller, Guid Defender)[] Firings(GameFacade game) =>
        game.LiveStack.GetAll().OfType<TriggeredAbility>().Select(firing =>
            (firing.Id, firing.SourceObject, firing.Controller.Id, ((Player)firing.TriggeringAttack!.Attacked!).Id)).ToArray();

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Permanent Dragon(GameFacade game) =>
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Scourge);

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        return LiveTable.Create(new Seat(Battlefield: [Scourge]), new Seat()).Facade;
    }
}
