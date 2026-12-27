using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class OpponentNontokenSacrificeReplayTests
{
    private const string Spell = "Opt";
    private const int Seed = 352985826;

    [Fact]
    public async Task SavingBetweenChoicesPreservesTheFirstAnswerAndAllowsAnIndependentSecondAnswer()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await Start(live, prompts);
        first.PlayerId.Should().Be(live.Bob.Id);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => live.SubmitAsync(
            new ChoiceCommand(first.ChoiceView!.Kind, []) { PlayerId = first.PlayerId }).WaitAsync(HangGuard.Bound));
        var second = await Answer(live, prompts, first, Pick(first, "Hill Giant"));
        second.PlayerId.Should().Be(live.Seats[2].Id);
        second.Label.Should().Contain("Hill Giant");
        live.Bob.Zones.Battlefield.CardsView.Should().Contain(card => card.Name == "Hill Giant");
        var checkpoint = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        await Answer(live, prompts, second, Pick(second, "Grizzly Bears"));
        var expected = Fingerprint(live);

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(checkpoint, replayPrompts);
        var replayed = await Next(replayPrompts);
        replayed.Label.Should().Be(second.Label);
        replayed.PlayerId.Should().Be(second.PlayerId);
        replayed.Candidates!.Select(card => card.InstanceId).Should().Equal(second.Candidates!.Select(card => card.InstanceId));
        await Answer(replay, replayPrompts, replayed, Pick(replayed, "Grizzly Bears"));
        Fingerprint(replay).Should().Be(expected);

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(checkpoint, forkPrompts);
        var forked = await Next(forkPrompts);
        await Answer(fork, forkPrompts, forked, Pick(forked, "Memnite"));
        fork.Seats[2].Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Memnite");
        fork.Bob.Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Hill Giant");
        Fingerprint(live).Should().Be(expected);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("during")]
    [InlineData("after")]
    public async Task AnOpponentWhoLeavesAroundTheirChoiceDoesNotStopTheNextSeat(string when)
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        if (when == "before") await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);

        var prompt = await Start(live, prompts);
        if (when == "after")
        {
            prompt = await Answer(live, prompts, prompt, Pick(prompt, "Hill Giant"));
            await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);
            // The next seat's prompt is put again without the choice of a player who has left (CR 800.4a).
            while (prompt.Label!.Contains("Hill Giant", StringComparison.Ordinal)) prompt = await Next(prompts);
        }
        if (when == "during")
        {
            prompt.PlayerId.Should().Be(live.Bob.Id);
            await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        prompt.PlayerId.Should().Be(live.Seats[2].Id);
        await Answer(live, prompts, prompt, Pick(prompt, "Grizzly Bears"));
        live.Seats[2].Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Grizzly Bears");
    }

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repository = EmbeddedCardRepository.Shared;
        string[][] initial = [[Spell, "Island"], ["Hill Giant", "Darksteel Myr"], ["Grizzly Bears", "Memnite"], []];
        var seats = initial.Select((cards, i) => new SeatSetup($"Player {i + 1}",
            cards.Concat(Enumerable.Repeat("Island", 16))
                .Select(name => DeckCardShellBuilder.Build(repository.GetByName(name)!)).ToList())).ToList();
        var game = GameFacade.Create(new GameSetup(seats, repository, new GameOptions
        {
            UnprovedCardsArePlayable = true,
            DefinitionOverrides = new Dictionary<string, CardDefinition>
            {
                [Spell] = OpponentNontokenSacrificeInAGameTests.Definition(Spell, "{U}"),
            },
        }));
        for (var i = 0; i < seats.Count; i++)
            foreach (var name in initial[i])
            {
                var player = game.Seats[i];
                var card = player.Zones.Library.CardsView.First(one => one.Name == name);
                game.Place(player, card, name == Spell ? ZoneType.Hand : ZoneType.Battlefield);
            }
        return game;
    }

    private static async Task<PromptDto> Start(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);
        var prompt = await Next(prompts);
        for (var i = 0; i < 60; i++)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChoiceCommand))
                && prompt.Label?.Contains("to sacrifice", StringComparison.Ordinal) == true)
                return prompt;
            var spell = game.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == Spell);
            var cast = spell is not null && game.CurrentPhase == StepStateType.PreCombatMain && prompt.PlayerId == game.Alice.Id
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
            var action = cast ? LiveTable.Cast(spell!)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, action);
        }
        throw new InvalidOperationException("The spell did not reach its first sacrifice prompt.");
    }

    private static ChoiceCommand Pick(PromptDto prompt, string name) =>
        new(prompt.ChoiceView!.Kind, [prompt.Candidates!.Single(card => card.Name == name).InstanceId]);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<GameFacade> Restore(GameSnapshot snapshot, Channel<PromptDto> prompts) =>
        GameFacade.FromSnapshot(snapshot, Position, game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts)
    {
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) next = later;
        return next;
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
