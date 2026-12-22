using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A destroy or exile spell in a saved game: the log saved at the target prompt, and with the spell on the stack,
/// is played again to the same offer, the same removal and the same state (CR 601.2c, 608.2b).</summary>
public sealed class TargetedRemovalSpellReplayTests
{
    private const int Seed = 348809445;

    [Theory]
    [InlineData("Terminate", "Swamp", "Mountain")]
    [InlineData("Vanishing Verse", "Plains", "Swamp")]
    public async Task SavedAtTheTargetPromptAndOnTheStack_TheSamePermanentLeaves(string name, string first, string second)
    {
        GameFacade Position() => LiveTable.Create(new Seat(Hand: [name], Battlefield: [first, second]),
            new Seat(Battlefield: ["Hill Giant", "Grizzly Bears", "Ornithopter"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var spell = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == name);

        var asked = await Next(prompts);
        while (!asked.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            asked = await Answer(live, prompts, asked,
                asked.PlayerId == live.Alice.Id && asked.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, asked));
        var atThePrompt = Save(live);
        var stacked = await Announce(live, prompts, asked);
        var onTheStack = Save(live);
        var expected = await Resolve(live, prompts, stacked, name);

        foreach (var (snapshot, announced) in new[] { (atThePrompt, false), (onTheStack, true) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var again = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => again.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(again);
            while (again.Reader.TryRead(out var later)) restored = later;
            var saved = announced ? stacked : asked;
            restored.PlayerId.Should().Be(saved.PlayerId);
            restored.ExpectedKinds.Should().Equal(saved.ExpectedKinds);
            (restored.Candidates ?? []).Select(c => c.InstanceId).Should().Equal((saved.Candidates ?? []).Select(c => c.InstanceId));
            if (!announced) restored = await Announce(replay, again, restored);
            replay.LiveStack.Count.Should().Be(1);
            (await Resolve(replay, again, restored, name)).Should().Be(expected);
        }
    }

    private static ICard Giant(GameFacade game) => game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Hill Giant");

    private static async Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([Giant(game).InstanceId]) : new ChooseManaCommand([]));
        return prompt;
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, string name)
    {
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());

        game.Alice.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Equal(name);
        game.Bob.Zones.Battlefield.GetCards().Select(c => c.Name).Should().BeEquivalentTo("Grizzly Bears", "Ornithopter");
        var gone = name == "Terminate" ? game.Bob.Zones.Graveyard : game.Bob.Zones.Exile;
        gone.GetCards().Select(c => c.Name).Should().Equal("Hill Giant");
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
