using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NamedCreatureTokensInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAtTheLegendChoiceReplaysTheOfferAndAllowsItsControllerToLeave(bool concede)
    {
        const int seed = 291;
        static GameFacade Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Parallel Lives"]), new Seat(), new Seat(), new Seat());
            table.StartInHand(table.Alice, DefinitionBuild.Build(Definition(Fallback), table.Alice));
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var observing = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var entries = new List<ObjectRef>();
        RecordEntries(live, entries);
        var spell = Assert.Single(live.Alice.Zones.Hand.CardsView);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var choice = await Next(prompts);
        while (choice.Label?.StartsWith("Legend rule", StringComparison.Ordinal) != true)
        {
            var command = choice.PlayerId == live.Alice.Id && choice.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, choice);
            choice = await Answer(live, prompts, choice, command);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, choice);
        Assert.Equal(2, entries.Count);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var replayEntries = new List<ObjectRef>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position, facade =>
        {
            facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next));
            RecordEntries(facade, replayEntries);
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(choice.Label, restored.Label);
        Assert.Equal(choice.PlayerId, restored.PlayerId);
        Assert.Equal(choice.ChoiceOptions, restored.ChoiceOptions);
        Assert.Equal(entries, replayEntries);
        if (concede)
        {
            await replay.ConcedeAsync(replay.Alice.Id).WaitAsync(HangGuard.Bound);
            Assert.True(replay.Alice.HasLost);
            Assert.All(replay.Seats, seat => Assert.Empty(Tokens(seat)));
            return;
        }
        Assert.Equal(expected, await Finish(replay, replayPrompts, restored));
    }

    private static async Task<(ObjectRef Kept, string Fingerprint)> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto choice)
    {
        Assert.Equal(2, choice.ChoiceOptions!.Count);
        Assert.Equal(2, Tokens(game.Alice).Count());
        Assert.All(Tokens(game.Alice), token => Assert.True(token.HasEffectiveKeyword("Haste")));
        await Answer(game, prompts, choice, new ChoiceCommand(choice.ChoiceView!.Kind, [choice.ChoiceOptions[1].Id]));
        var token = Assert.Single(Tokens(game.Alice));
        Assert.Equal(Ragavan, token.Name);
        Assert.True(token.HasEffectiveKeyword("Haste"));
        return (token.Ref, StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true));
    }

    private static void RecordEntries(GameFacade game, List<ObjectRef> entries) =>
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true, Name: Ragavan } token)
                entries.Add(token.Ref);
        });

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
