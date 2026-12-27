using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OwnMainCastInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingOnTheStackReplaysTheSameBranch(int seats)
    {
        const int seed = 505;
        const string name = "Opt";

        GameFacade Position()
        {
            var repo = EmbeddedCardRepository.Shared;
            ICard Shell(string card) => DeckCardShellBuilder.Build(repo.GetByName(card)!);
            var setup = Enumerable.Range(0, seats).Select(index => new SeatSetup($"Seat {index + 1}",
                (index == 0 ? Enumerable.Repeat("Island", 16).Append(name) : Enumerable.Repeat("Island", 16))
                    .Select(Shell).ToList())).ToList();
            var facade = GameFacade.Create(new GameSetup(setup, repo, new GameOptions
            {
                DefinitionOverrides = new Dictionary<string, CardDefinition> { [name] = Definition(name, "{0}") },
            }));
            facade.Place(facade.Alice, facade.Alice.Zones.Library.CardsView.Single(card => card.Name == name), ZoneType.Hand);
            return facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var source = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == name);
        var current = await Next(prompts);
        while (live.LiveStack.IsEmpty)
        {
            var cast = current.PlayerId == live.Alice.Id && live.CurrentPhase == StateMachine.StepStateType.PreCombatMain
                && current.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true;
            current = await Send(live, prompts, current,
                cast ? LiveTable.Cast(source) : SnapshotReplayTests.NextCommand(live, current));
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var before = Fingerprint(live);
        var expected = await Resolve(live, prompts, current);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        current = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) current = later;
        Assert.Equal(before, Fingerprint(replay));
        Assert.Equal(expected, await Resolve(replay, replayPrompts, current));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!game.LiveStack.IsEmpty)
            prompt = await Send(game, prompts, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        Assert.Equal(23, game.Alice.LifeTotal);
        return Fingerprint(game);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Send(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand action)
    {
        await game.SubmitAsync(action with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
