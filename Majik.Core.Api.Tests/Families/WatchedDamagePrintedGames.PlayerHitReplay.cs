using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedDamagePrintedGames
{
    [Fact]
    public async Task TheDamagedSeatCanDiscardThroughTwoSavedForks()
    {
        const int seed = 317;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(livePrompts);
        for (var i = 0; i < 45 && !DiscardChoiceInAGameTests.IsDiscardQuestion(prompt); i++)
        {
            var answer = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([new(Attacker(live).InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, prompt);
            await Answer(live, prompt, answer);
            prompt = await Next(livePrompts);
        }

        Assert.True(DiscardChoiceInAGameTests.IsDiscardQuestion(prompt));
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.Equal(18, live.Bob.LifeTotal);
        var parentFingerprint = Fingerprint(live);
        var (fork, forkPrompt) = await Restore(Save(live));
        using (fork)
        {
            var (child, childPrompt) = await Restore(Save(fork));
            using (child)
            {
                Assert.Equal(prompt.Candidates!.Select(card => card.InstanceId), forkPrompt.Candidates!.Select(card => card.InstanceId));
                Assert.Equal(prompt.Candidates!.Select(card => card.InstanceId), childPrompt.Candidates!.Select(card => card.InstanceId));
                var childState = await Discard(child, childPrompt, "Island");
                Assert.Equal(parentFingerprint, Fingerprint(live));
                Assert.Equal(parentFingerprint, Fingerprint(fork));
                Assert.Equal(childState, await Discard(live, prompt, "Island"));
                Assert.NotEqual(childState, await Discard(fork, forkPrompt, "Swamp"));
            }
        }

        static GameFacade Position()
        {
            var facade = LiveTable.Create(new Seat(Battlefield: ["Abyssal Specter"]),
                new Seat(Hand: ["Island", "Swamp"]), new Seat()).Facade;
            Attacker(facade).ClearSummoningSickness();
            return facade;
        }

        static Permanent Attacker(GameFacade game) =>
            Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.CardsView));

        static GameSnapshot Save(GameFacade game) =>
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

        static async Task<(GameFacade, PromptDto)> Restore(GameSnapshot snapshot)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            var game = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var current = await Next(prompts);
            while (prompts.Reader.TryRead(out var later)) current = later;
            Assert.True(DiscardChoiceInAGameTests.IsDiscardQuestion(current));
            return (game, current);
        }

        static async Task<string> Discard(GameFacade game, PromptDto choice, string name)
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var watch = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var option = Assert.Single(choice.Candidates!, card => card.Name == name);
            await Answer(game, choice, new ChoiceCommand(choice.ChoiceView!.Kind, [option.InstanceId]));
            await Next(prompts);
            Assert.Contains(game.Bob.Zones.Graveyard.CardsView, card => card.Name == name);
            Assert.True(game.LiveStack.IsEmpty);
            return Fingerprint(game);
        }

        static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
            prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static Task Answer(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
