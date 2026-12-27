using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TurnHexproofInAGameTests
{
    [Fact]
    public async Task OwnTurnTargetabilitySurvivesSavingAndReplayingThePriorityPrompt()
    {
        const int seed = 109;
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var offer = await Next(prompts);
        while (offer.LegalActions is null)
        {
            await live.SubmitAsync(SnapshotReplayTests.NextCommand(live, offer) with { PlayerId = offer.PlayerId })
                .WaitAsync(HangGuard.Bound);
            offer = await Next(prompts);
        }
        Check(live);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var resumed = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) resumed = later;
        resumed.PlayerId.Should().Be(offer.PlayerId);
        resumed.ExpectedKinds.Should().Equal(offer.ExpectedKinds);
        Check(replay);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount, includeStackIdentity: true)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true));

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
                [new Seat(Battlefield: [Raider, Host]), new Seat(), new Seat(), new Seat()]).Facade;
        }

        static Task<PromptDto> Next(Channel<PromptDto> channel) => channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static void Check(GameFacade game)
        {
            using var scope = game.Game.EnterScope();
            foreach (var permanent in game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>())
            {
                Targetability.CanTarget(permanent, game.Alice, null).Should().BeTrue();
                Targetability.CanTarget(permanent, game.Bob, null).Should().BeFalse();
            }
        }
    }
}
