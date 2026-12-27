using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PerOpponentRemovalReplayTests
{
    private const int Seed = 348809445;
    // A proved sorcery is the saved fixture's host. Its override installs the Wave paragraph alone.
    private const string CardName = "Dreadbore";

    [Fact]
    public async Task ReplayingTheSecondPromptKeepsItsSeatAndCanDivergeIndependently()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await FirstTarget(live, prompts);
        var (stone, thopter, anthem) = Targets(live);
        first.Candidates!.Select(card => card.InstanceId).Should().BeEquivalentTo(new[] { stone, thopter });

        await Refuse(live, first, [stone, thopter]);
        await Refuse(live, first, [anthem]);
        var second = await Answer(live, prompts, first, new ChooseTargetsCommand([stone]));
        second.Candidates!.Select(card => card.InstanceId).Should().Equal(anthem);
        var paused = Save(live);
        var priority = await CompleteCast(live, prompts, second, [anthem]);
        var stacked = Save(live);
        var cloned = GameStateCloner.Clone(live.Seats, live.LiveStack);
        cloned.StackCopyIssues.Should().BeEmpty();
        using (cloned.Players[0].Game!.EnterScope())
        {
            ((Card)cloned.CardMap[stone]).ChangeController(cloned.Players[2]);
            var clonedSpell = (Spell)cloned.Stack!.Top!;
            clonedSpell.IsTargetLegal(0).Should().BeFalse();
            clonedSpell.IsTargetLegal(1).Should().BeTrue();
        }
        live.Bob.Zones.Battlefield.CardsView.Single(card => card.InstanceId == stone).Controller.Should().BeSameAs(live.Bob);
        var resolved = await Resolve(live, prompts, priority);

        foreach (var (snapshot, announced) in new[] { (paused, false), (stacked, true) })
        {
            var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await Restore(snapshot, restoredPrompts);
            var offer = await Next(restoredPrompts);
            if (!announced)
            {
                offer.Candidates!.Select(card => card.InstanceId).Should().Equal(anthem);
                await Refuse(restored, offer, [stone]);
                offer = await CompleteCast(restored, restoredPrompts, offer, [anthem]);
            }

            ((Spell)restored.LiveStack.Top!).ChosenTargets.Cast<ICard>().Select(card => card.InstanceId)
                .Should().Equal(stone, anthem);
            (await Resolve(restored, restoredPrompts, offer)).Should().Be(resolved);
        }

        var log = stacked.Log.ToArray();
        var earlier = log.First(entry => entry.Command is ChooseTargetsCommand);
        var later = Array.FindLastIndex(log, entry => entry.Command is ChooseTargetsCommand);
        log[later] = log[later] with { Command = earlier.Command, Operands = earlier.Operands };
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            Restore(stacked with { Log = log }, Channel.CreateUnbounded<PromptDto>()));

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(paused, forkPrompts);
        var forkOffer = await CompleteCast(fork, forkPrompts, await Next(forkPrompts), []);
        await Resolve(fork, forkPrompts, forkOffer);
        fork.Seats[2].Zones.Battlefield.CardsView.Should().Contain(card => card.Name == "Glorious Anthem");
        live.Seats[2].Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Glorious Anthem");
    }

    [Fact]
    public async Task TheEarlierSeatCanLeaveDuringTheSecondChoice()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await FirstTarget(live, prompts);
        var (stone, _, anthem) = Targets(live);
        await Answer(live, prompts, first, new ChooseTargetsCommand([stone]));

        await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);
        var renewed = await Next(prompts);
        renewed.Candidates!.Select(card => card.InstanceId).Should().Equal(anthem);
        var priority = await CompleteCast(live, prompts, renewed, [anthem]);
        ((Spell)live.LiveStack.Top!).ChosenTargets.Cast<ICard>().Select(card => card.InstanceId).Should().Equal(anthem);
        await Resolve(live, prompts, priority);
        live.Seats[2].Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Glorious Anthem");
    }

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repository = EmbeddedCardRepository.Shared;
        var definition = PerOpponentRemovalInAGameTests.Definition(CardName, "{B}{R}");
        string[][] initial =
        [
            [CardName, "Swamp", "Mountain"],
            ["Mind Stone", "Ornithopter"],
            ["Glorious Anthem"],
            [],
        ];
        ICard Shell(string name) => DeckCardShellBuilder.Build(repository.GetByName(name)!);
        var seats = initial.Select((cards, i) => new SeatSetup($"Player {i + 1}",
            cards.Concat(Enumerable.Repeat("Island", 16)).Select(Shell).ToList())).ToList();
        var game = GameFacade.Create(new GameSetup(seats, repository, new GameOptions
        {
            UnprovedCardsArePlayable = true,
            DefinitionOverrides = new Dictionary<string, CardDefinition> { [CardName] = definition },
        }));
        foreach (var player in game.Seats)
            foreach (var card in player.Zones.Library.CardsView.Where(card => card.Name != "Island").ToArray())
                game.Place(player, card, card.Name == CardName ? ZoneType.Hand : ZoneType.Battlefield);
        return game;
    }

    private static (Guid Stone, Guid Thopter, Guid Anthem) Targets(GameFacade game) =>
        (Find(game, 1, "Mind Stone"), Find(game, 1, "Ornithopter"), Find(game, 2, "Glorious Anthem"));

    private static Guid Find(GameFacade game, int seat, string name) =>
        game.Seats[seat].Zones.Battlefield.CardsView.Single(card => card.Name == name).InstanceId;

    private static async Task<PromptDto> FirstTarget(GameFacade game, Channel<PromptDto> prompts)
    {
        var spell = game.Alice.Zones.Hand.CardsView.Single(card => card.Name == CardName);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);
        var prompt = await Next(prompts);
        for (var i = 0; i < 40; i++)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return prompt;
            var cast = game.CurrentPhase == StepStateType.PreCombatMain && prompt.PlayerId == game.Alice.Id
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
            prompt = await Answer(game, prompts, prompt, cast ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(game, prompt));
        }
        throw new InvalidOperationException("The cast did not reach its first target prompt.");
    }

    private static async Task Refuse(GameFacade game, PromptDto prompt, Guid[] targets)
    {
        var count = game.Log.Actions.Count;
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => game.SubmitAsync(
            new ChooseTargetsCommand(targets) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound));
        game.Log.Actions.Should().HaveCount(count);
    }

    private static async Task<PromptDto> CompleteCast(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, Guid[] targets)
    {
        var prompt = await Answer(game, prompts, offer, new ChooseTargetsCommand(targets));
        while (game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new ChooseManaCommand([]));
        return prompt;
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<GameFacade> Restore(GameSnapshot snapshot, Channel<PromptDto> prompts)
    {
        return await GameFacade.FromSnapshot(snapshot, Position,
            game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
    }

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
