using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CounteredCreatureManaInAGameTests
{
    [Fact]
    public async Task AReplayedEntryTriggerRestoresTheGrantForTheSubsequentCast()
    {
        const int seed = 349;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Rishkar, "Llanowar Elves"], Battlefield: ["Forest", "Forest", "Forest", "Grizzly Bears"], Library: ScenarioKit.Library),
            new Seat(Library: ScenarioKit.Library)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var rishkar = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Rishkar);
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            GameCommand command = prompt.TargetsView is not null ? new ChooseTargetsCommand([Recipient(live).InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.LegalActions?.CastableCardIds.Contains(rishkar.InstanceId) == true ? LiveTable.Cast(rishkar)
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await CastWithGrant(live, prompts, prompt);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(expected, await CastWithGrant(replay, replayPrompts, restored));
    }

    private static async Task<string> CastWithGrant(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var elf = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Llanowar Elves");
        var confirmed = false;
        while (game.LiveStack.Top is not StackSpell actual || !ReferenceEquals(actual.Card, elf))
        {
            GameCommand command;
            if (prompt.ManaPayment is { } payment)
            {
                var plan = Assert.IsType<PaymentPlanDto>(payment.Proposal);
                Assert.Equal(Recipient(game).InstanceId, Assert.Single(plan.Activations).PermanentId);
                Assert.Equal("{G}", Assert.Single(plan.Assignments!).Pays);
                confirmed = true;
                command = new ChooseManaCommand([], Plan: plan);
            }
            else
                command = prompt.LegalActions?.CastableCardIds.Contains(elf.InstanceId) == true
                    ? LiveTable.Cast(elf) : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, command);
        }
        Assert.True(confirmed);
        Assert.True(Recipient(game).IsTapped);
        Assert.Equal(1, Recipient(game).Counters.Count(CounterType.PlusOnePlusOne));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Permanent Recipient(GameFacade game) =>
        (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
