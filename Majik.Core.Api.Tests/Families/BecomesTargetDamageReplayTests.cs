using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BecomesTargetDamageReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothFiringsReplayBeforeOrAfterOrdering(bool stacked)
    {
        const int seed = 6630;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Thunderbreak Regent", "Universal Automaton", "Grizzly Bears"]),
            new Seat(), new Seat(),
            new Seat(Hand: ["Panic Attack"], Battlefield: ["Mountain", "Mountain", "Mountain"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var caster = live.Seats[3];
        var spell = caster.Zones.Hand.CardsView.Single(c => c.Name == "Panic Attack");
        var targets = live.Alice.Zones.Battlefield.CardsView.Select(c => c.InstanceId).ToArray();
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        var cast = false;
        while (!prompt.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
        {
            var offered = !cast && prompt.PlayerId == caster.Id && live.CurrentPhase == StepStateType.PreCombatMain
                && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true;
            cast |= offered;
            var command = offered ? LiveTable.Cast(spell)
                : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand(targets)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        Assert.Equal(2, prompt.TriggerOptions!.Count);
        var order = prompt.TriggerOptions!.Reverse().Select(o => o.TriggerId).ToArray();
        if (stacked) prompt = await Announce(live, prompts, prompt);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, prompt);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(prompt.TriggerOptions?.Select(o => o.TriggerId), restored.TriggerOptions?.Select(o => o.TriggerId));
        Assert.Equal(expected, await Finish(replay, repeated, restored));

        Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> channel, PromptDto question) =>
            Answer(game, channel, question, new OrderTriggersCommand(order));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto question)
        {
            if (!stacked) question = await Announce(game, channel, question);
            Assert.Equal(3, game.LiveStack.Count);
            Assert.All(game.LiveStack.GetAll().Skip(1).Cast<TriggeredAbility>(), ability =>
            {
                Assert.Same(game.Alice, ability.Controller);
                Assert.Same(game.Seats[3], ability.Firing.Player);
                Assert.Null(ability.Firing.TargetingEntry);
                Assert.Empty(ability.TargetRequests);
            });
            while (game.LiveStack.Count > 0)
                question = await Answer(game, channel, question, new PassPriorityCommand());
            Assert.Equal(new[] { 20, 20, 20, 14 }, game.Seats.Select(p => p.LifeTotal));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> channel) =>
        channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(channel);
    }
}
