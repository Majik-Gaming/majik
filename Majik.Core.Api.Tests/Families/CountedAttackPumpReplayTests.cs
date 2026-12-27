using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CountedAttackPumpReplayTests
{
    private const string Korok = "Korok, Liberated Rage";
    private const int Seed = 4096;

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    public async Task ATriggerOnTheSavedStackReplaysWithItsDeclaredOpponents(int seats, int bonus)
    {
        GameFacade Build()
        {
            var alice = new Seat(Battlefield: [Korok, "Grizzly Bears", "Goblin Piker"]);
            return (seats == 2 ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var original = Build();
        var findOriginal = Channel.CreateUnbounded<PromptDto>();
        using var originalSubscription = original.SubscribePrompts(prompt => findOriginal.Writer.TryWrite(prompt));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);
        var originalAsk = await Next(findOriginal);
        while (original.LiveStack.IsEmpty)
            originalAsk = await Answer(original, findOriginal, originalAsk, Command(original, originalAsk));
        Assert.Single(original.LiveStack.GetAll());
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var findReplay = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Build,
            game => game.SubscribePrompts(prompt => findReplay.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var replayAsk = await Next(findReplay);
        while (findReplay.Reader.TryRead(out var more)) replayAsk = more;
        Assert.Single(replay.LiveStack.GetAll());
        Assert.Equal(originalAsk.ExpectedKinds, replayAsk.ExpectedKinds);

        foreach (var (game, prompts, asked) in new[] { (original, findOriginal, originalAsk), (replay, findReplay, replayAsk) })
        {
            Assert.Equal(2, Bears(game).GetEffectivePower());
            var prompt = asked;
            while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
            Assert.Equal((2 + bonus, 2 + bonus), (Bears(game).GetEffectivePower(), Bears(game).GetEffectiveToughness()));
        }
        Assert.Equal(StateFingerprint.Of(original.Seats, original.LiveStack, original.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        GameCommand Command(GameFacade game, PromptDto prompt) => prompt.AttackOptions is null
            ? SnapshotReplayTests.NextCommand(game, prompt)
            : new DeclareAttackersCommand(
            [
                new AttackerDeclarationDto(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Single(card => card.Name == Korok).InstanceId, game.Bob.Id),
                new AttackerDeclarationDto(Bears(game).InstanceId, game.Seats[bonus].Id),
            ]);
    }

    private static Permanent Bears(GameFacade game) => game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Single(card => card.Name == "Grizzly Bears");

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
