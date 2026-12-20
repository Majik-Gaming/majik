using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AtarkaWorldRenderInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothFourthSeatAttackersKeepTheirOwnFiringsAfterReplay(bool reverse)
    {
        const int seed = 348849297;
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));

        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand(
                    [new(Bearer(live, "Thunderbreak Regent").InstanceId, live.Alice.Id),
                     new(Bearer(live, "Universal Automaton").InstanceId, live.Bob.Id)])
                : offer.ExpectedKinds.Contains(nameof(OrderTriggersCommand)) && reverse
                    ? new OrderTriggersCommand(offer.TriggerOptions!.Select(option => option.TriggerId).Reverse().ToArray())
                    : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        live.CurrentPhase.Should().Be(StepStateType.DeclareAttackers);
        var original = Firings(live);
        original.Should().HaveCount(2);
        original.Select(firing => firing.Attacker).Should().BeEquivalentTo(
            [Bearer(live, "Thunderbreak Regent").Ref, Bearer(live, "Universal Automaton").Ref]);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Firings(replay).Should().Equal(original);

        var expected = await Finish(live, prompts, offer);
        (await Finish(replay, replayPrompts, restored)).Should().Be(expected);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(), new Seat(), new Seat(),
                new Seat(Battlefield: [Atarka, "Thunderbreak Regent", "Universal Automaton"])).Facade;
        }

        static Permanent Bearer(GameFacade game, string name) =>
            game.Seats[3].Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == name);

        static (Guid Id, ObjectRef? Source, ObjectRef Attacker)[] Firings(GameFacade game) =>
            [.. game.LiveStack.GetAll().OfType<TriggeredAbility>()
                .Select(firing => (firing.Id, firing.SourceObject, firing.TriggeringObject!.Object))];

        static Task<PromptDto> Next(Channel<PromptDto> channel) =>
            channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(channel);
        }

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto prompt)
        {
            while (game.CurrentPhase != StepStateType.PostCombatMain)
                prompt = await Answer(game, channel, prompt, SnapshotReplayTests.NextCommand(game, prompt));

            CombatAbilities.HasDoubleStrike(Bearer(game, Atarka)).Should().BeFalse();
            CombatAbilities.HasDoubleStrike(Bearer(game, "Thunderbreak Regent")).Should().BeTrue();
            CombatAbilities.HasDoubleStrike(Bearer(game, "Universal Automaton")).Should().BeTrue();
            game.Alice.LifeTotal.Should().Be(12);
            game.Bob.LifeTotal.Should().Be(18);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
