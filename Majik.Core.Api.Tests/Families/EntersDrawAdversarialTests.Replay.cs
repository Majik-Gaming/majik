using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntersDrawAdversarialTests
{
    [Fact]
    public async Task ThePendingDraw_ReplaysWithTheSameSourceCostAndDrawnCard()
    {
        const int seed = 6424;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Strix], Battlefield: ["Island", "Swamp"], Library: Library(12)),
            new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var stop = new CancellationTokenSource();
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Strix);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
            {
                GameCommand command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([])
                    : prompt.PlayerId == live.Alice.Id
                    && prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                    ? LiveTable.Cast(card)
                    : SnapshotReplayTests.NextCommand(live, prompt);
                prompt = await Answer(live, prompts.Reader, prompt, command);
            }
            ((ITriggeredAbility)live.LiveStack.Top!).Source.Should().BeSameAs(card);

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var restored = replay.LiveStack.Top.Should().BeAssignableTo<ITriggeredAbility>().Subject;
            ((ICard)restored.Source!).InstanceId.Should().Be(card.InstanceId);
            restored.Controller.Should().BeSameAs(replay.Alice);
            Fingerprint(replay).Should().Be(Fingerprint(live));

            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            var expected = await Finish(live, prompts.Reader, prompt);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(expected);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        static string Fingerprint(GameFacade facade) => StateFingerprint.Of(facade.Seats, facade.LiveStack,
            facade.Triggers.PendingCount, includeStackIdentity: true);

        static async Task<(Guid DrawnCard, string State)> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            var draws = new List<CardDrawnEvent>();
            facade.EventBus.Subscribe<CardDrawnEvent>(draws.Add);
            var top = facade.Alice.Zones.Library.GetCards().First();
            var handBefore = facade.Alice.Zones.Hand.Count;
            while (facade.LiveStack.Count != 0) prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
            draws.Should().ContainSingle().Which.Should().Match<CardDrawnEvent>(d => d.Player == facade.Alice && d.Card == top);
            facade.Alice.Zones.Hand.Count.Should().Be(handBefore + 1);
            facade.Alice.Zones.Battlefield.GetCards().OfType<Land>().Should().OnlyContain(land => land.IsTapped);
            return (top.InstanceId, Fingerprint(facade));
        }
    }
}
