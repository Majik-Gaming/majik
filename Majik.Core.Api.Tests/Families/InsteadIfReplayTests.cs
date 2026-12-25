using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Scute Swarm's "instead" saved with the ability on the stack and rebuilt: the rebuilt game counts the lands as
/// it resolves and ends as the first did (CR 608.2c, 608.2h).</summary>
[OwnCardRows("save and replay with the landfall ability on the stack")]
public sealed class InsteadIfReplayTests
{
    private const int Seed = 7003;

    [Theory]
    [InlineData(2, 4)]
    [InlineData(4, 5)]
    public async Task SavedWithTheAbilityOnTheStack_TheRebuiltGameMakesTheSameToken(int seats, int lands)
    {
        GameFacade Position()
        {
            var alice = new Seat(Hand: ["Forest"], Battlefield: ["Scute Swarm", .. Enumerable.Repeat("Forest", lands)]);
            var foe = new Seat(Battlefield: ["Hill Giant"]);
            return (seats == 2 ? LiveTable.Create(alice, foe) : LiveTable.Create(alice, foe, new Seat(), new Seat())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        GameSnapshot? saved = null;
        var expected = await Finish(live, prompts, await Next(prompts), () => saved ??= Save(live));

        Assert.NotNull(saved);
        Assert.Contains(lands >= 5 ? "copies 2" : "insects 1", expected);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved!, Position,
            facade => facade.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var prompt = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) prompt = later;
        Assert.Equal(expected, await Finish(replay, repeated, prompt, () => { }));
    }

    // Plays the Forest and passes until the ability has resolved.
    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Action onStack)
    {
        var fired = false;
        while (true)
        {
            var forest = game.Alice.Zones.Hand.CardsView.OfType<Card>().FirstOrDefault(card => card.Name == "Forest");
            fired |= !game.LiveStack.IsEmpty;
            if (forest is null && game.LiveStack.IsEmpty && prompt.LegalActions is not null) break;
            GameCommand command;
            if (forest is not null && prompt.LegalActions is { } legal && prompt.PlayerId == game.Alice.Id
                && legal.PlayableLandIds.Contains(forest.InstanceId))
                command = new PlayLandCommand(forest.InstanceId);
            else command = SnapshotReplayTests.NextCommand(game, prompt);

            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
            if (!game.LiveStack.IsEmpty && prompt.LegalActions is not null) onStack();
        }

        var tokens = game.Alice.Zones.Battlefield.CardsView.Where(card => card.Name != "Forest").ToList();
        Assert.True(fired);
        return $"copies {tokens.Count(card => card.Name == "Scute Swarm")}\ninsects {tokens.Count(card => card.Name == "Insect Token")}\n"
            + StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
