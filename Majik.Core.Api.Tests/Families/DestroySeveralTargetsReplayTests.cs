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

public sealed class DestroySeveralTargetsReplayTests
{
    private const string Spell = "Decimate";
    private const string Commander = "Bello, Bard of the Brambles";
    private const int Seed = 6487;

    [Fact]
    public async Task PendingAndStackedDeclarationsReplayWithTheSameOverlappingTarget()
    {
        static GameFacade Position() => LiveTable.CreateCommander(
            new Seat(Hand: [Spell], Battlefield: ["Mountain", "Forest", "Forest", "Forest"]), Commander,
            new Seat(Battlefield: ["Ornithopter", "Glorious Anthem", "Forest"]), Commander).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Spell);
        var prompt = await Next(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            var action = prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, action);
        }

        var pending = Save(live);
        prompt = await Announce(live, prompts, prompt);
        var stacked = Save(live);
        var expected = await Resolve(live, prompts, prompt);

        foreach (var (snapshot, duringAnnouncement) in new[] { (pending, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(repeated);
            while (repeated.Reader.TryRead(out var later)) restored = later;
            if (duringAnnouncement) restored = await Announce(replay, repeated, restored);
            Assert.Equal(prompt.PlayerId, restored.PlayerId);
            Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
            Assert.Equal(expected, await Resolve(replay, repeated, restored));
        }
    }

    private static async Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        string[] ordered = ["Ornithopter", "Ornithopter", "Glorious Anthem", "Forest"];
        var slot = 0;
        while (game.LiveStack.IsEmpty)
        {
            GameCommand command;
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                var name = ordered[slot++];
                var target = game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == name);
                command = new ChooseTargetsCommand([target.InstanceId]);
            }
            else
            {
                Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
                command = new ChooseManaCommand([]);
            }

            prompt = await Answer(game, prompts, prompt, command);
        }

        Assert.Equal(4, slot);
        return prompt;
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        Assert.Contains(game.Alice.Zones.Graveyard.CardsView, card => card.Name == Spell);
        Assert.Equal(new[] { "Forest", "Glorious Anthem", "Ornithopter" },
            game.Bob.Zones.Graveyard.CardsView.Select(card => card.Name).Order(StringComparer.Ordinal));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
