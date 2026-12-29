using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TokenCreationReplacementInAGameTests
{
    [Fact]
    public async Task AReplayAtTheOrderChoiceCreatesTheSameBatch()
    {
        const int seed = 61416;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Bestial Menace"],
                Battlefield: ["Parallel Lives", "Peregrin Took", "Forest", "Forest", "Forest", "Forest", "Forest"]),
            new Seat(), new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        var liveMoves = new List<CardsMovedTogetherEvent>();
        using var live = Position();
        using var liveSubscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        live.EventBus.Subscribe<CardsMovedTogetherEvent>(liveMoves.Add);

        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var choice = await Next(livePrompts);
        for (var i = 0; choice.ModeOptions is not { Count: 2 }; i++)
        {
            Assert.True(i < 100, "The spell should offer a replacement order.");
            var spell = live.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == "Bestial Menace");
            var command = choice switch
            {
                _ when choice.ExpectedKinds.Contains(nameof(ChooseManaCommand)) => new ChooseManaCommand([]),
                _ when choice.PlayerId == live.Alice.Id && spell is not null
                    && choice.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true => LiveTable.Cast(spell),
                _ => SnapshotReplayTests.NextCommand(live, choice),
            };
            choice = await Answer(live, livePrompts, choice, command);
        }
        Assert.Equal(live.Alice.Id, choice.PlayerId);
        Assert.Empty(liveMoves);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        await Finish(live, livePrompts, choice);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var replayMoves = new List<CardsMovedTogetherEvent>();
        using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
        {
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
            facade.EventBus.Subscribe<CardsMovedTogetherEvent>(replayMoves.Add);
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        Assert.Equal(choice.ChoiceOptions, restored.ChoiceOptions);
        Assert.Equal(choice.ModeOptions, restored.ModeOptions);
        await Finish(replay, replayPrompts, restored);

        var arrivals = Assert.Single(liveMoves).Moves.Moves;
        Assert.Equal(8, arrivals.Count);
        Assert.Equal(arrivals.Select(move => Assert.IsAssignableFrom<Permanent>(move.ArrivedCard).Ref),
            Assert.Single(replayMoves).Moves.Moves.Select(move => Assert.IsAssignableFrom<Permanent>(move.ArrivedCard).Ref));

        static async Task<PromptDto> Next(Channel<PromptDto> prompts)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var newer)) prompt = newer;
            return prompt;
        }

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(prompts);
        }

        static async Task Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto choice)
        {
            var command = choice.ChoiceView is { } view
                ? (GameCommand)new ChoiceCommand(view.Kind, [choice.ChoiceOptions![0].Id])
                : new ChooseModeCommand(0);
            var prompt = await Answer(game, prompts, choice, command);
            while (!game.LiveStack.IsEmpty)
                prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        }
    }
}
