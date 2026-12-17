using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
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

namespace Majik.Core.Api.Tests.Families;

public sealed partial class UndyingLinesInAGameTests
{
    [Fact]
    public async Task AStackedUndyingTriggerReplaysWithItsOriginalSourceAndCounter()
    {
        const int seed = 6455;
        const string sweeper = "Day of Judgment";
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [sweeper], Battlefield: [Ghoul, "Plains", "Plains", "Plains", "Plains"]), new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var bearer = (Permanent)live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Ghoul);
        var dying = bearer.Ref;
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == sweeper);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not TriggeredAbility { KeywordName: Keyword })
            {
                var command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                        ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt);
                prompt = await Answer(live, prompts.Reader, prompt, command);
            }

            bearer.Zone.Should().Be(ZoneType.Graveyard);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var trigger = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            trigger.SourceObject.Should().Be(dying);
            trigger.Controller.Should().Be(replay.Alice);
            Fingerprint(replay).Should().Be(Fingerprint(live));

            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            await Finish(live, prompts.Reader, prompt);
            await Finish(replay, replayPrompts.Reader, replayPrompt);
            Fingerprint(replay).Should().Be(Fingerprint(live));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        static async Task Finish(GameFacade game, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (game.LiveStack.Count != 0) prompt = await Answer(game, reader, prompt, new PassPriorityCommand());
            var returned = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Ghoul);
            returned.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        }

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
