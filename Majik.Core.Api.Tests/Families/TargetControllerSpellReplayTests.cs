using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A removal whose controller may search, in a saved game: the log saved at the target prompt, with the spell on the
/// stack and at the controller's choice is played again to the same prompts and the same state (CR 608.2h, 701.23a).</summary>
public sealed class TargetControllerSpellReplayTests
{
    private const int Seed = 361693121;

    [Theory]
    [InlineData("Path to Exile", "Plains", "Plains")]
    [InlineData("Assassin's Trophy", "Swamp", "Forest")]
    public async Task SavedAtTheTargetOnTheStackAndAtTheSearch_TheSameLandIsFound(string name, string first, string second)
    {
        GameFacade Position() => LiveTable.Create(new Seat(Hand: [name], Battlefield: [first, second]),
            new Seat(Battlefield: ["Hill Giant"], Library: ["Forest", "Mountain", "Island"])).Facade;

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
        var atTheTarget = Save(live);
        var stacked = await Announce(live, prompts, asked);
        var onTheStack = Save(live);
        var search = stacked;
        while (!search.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
            search = await Answer(live, prompts, search, new PassPriorityCommand());
        var atTheSearch = Save(live);
        search.PlayerId.Should().Be(live.Bob.Id, "the target's controller searches");
        var expected = await Resolve(live, prompts, search);

        foreach (var (snapshot, saved) in new[] { (atTheTarget, asked), (onTheStack, stacked), (atTheSearch, search) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var again = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(prompt => again.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var restored = await Next(again);
            while (again.Reader.TryRead(out var later)) restored = later;
            restored.PlayerId.Should().Be(saved.PlayerId);
            restored.ExpectedKinds.Should().Equal(saved.ExpectedKinds);
            if (ReferenceEquals(saved, asked)) restored = await Announce(replay, again, restored);
            while (!restored.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
                restored = await Answer(replay, again, restored, new PassPriorityCommand());
            (await Resolve(replay, again, restored)).Should().Be(expected);
        }
    }

    private static async Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var giant = game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Hill Giant");
        while (game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([giant.InstanceId]) : new ChooseManaCommand([]));
        return prompt;
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        prompt = await Answer(game, prompts, prompt, new ChooseYesNoCommand(true));
        while (prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
            prompt = await Answer(game, prompts, prompt, new ChooseLibraryPickCommand(prompt.Candidates![0].InstanceId));

        game.LiveStack.IsEmpty.Should().BeTrue();
        game.Bob.Zones.Battlefield.GetCards().Should().ContainSingle().Which.HasSupertype(CardSupertype.Basic)
            .Should().BeTrue("a basic land took the Giant's place");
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
