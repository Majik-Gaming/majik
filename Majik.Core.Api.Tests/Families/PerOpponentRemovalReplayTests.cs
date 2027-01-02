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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayingTheSecondPromptKeepsItsSeatAndCanDivergeIndependently(bool changesControl)
    {
        using var live = Position(changesControl);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await FirstTarget(live, prompts);
        var (stone, thopter, anthem) = Targets(live, changesControl);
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
        var resolved = await ResolveWithEvents(live, prompts, priority);
        AssertAffected(live, changesControl, anthem);

        foreach (var (snapshot, announced) in new[] { (paused, false), (stacked, true) })
        {
            var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await Restore(snapshot, restoredPrompts, changesControl);
            var offer = await Next(restoredPrompts);
            if (!announced)
            {
                offer.Candidates!.Select(card => card.InstanceId).Should().Equal(anthem);
                await Refuse(restored, offer, [stone]);
                offer = await CompleteCast(restored, restoredPrompts, offer, [anthem]);
            }

            ((Spell)restored.LiveStack.Top!).ChosenTargets.Cast<ICard>().Select(card => card.InstanceId)
                .Should().Equal(stone, anthem);
            var replay = await ResolveWithEvents(restored, restoredPrompts, offer);
            replay.Fingerprint.Should().Be(resolved.Fingerprint);
            replay.Events.Should().NotBeEmpty().And.Equal(resolved.Events);
            AssertAffected(restored, changesControl, anthem);
        }

        var log = stacked.Log.ToArray();
        var earlier = log.First(entry => entry.Command is ChooseTargetsCommand);
        var later = Array.FindLastIndex(log, entry => entry.Command is ChooseTargetsCommand);
        log[later] = log[later] with { Command = earlier.Command, Operands = earlier.Operands };
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            Restore(stacked with { Log = log }, Channel.CreateUnbounded<PromptDto>(), changesControl));

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(paused, forkPrompts, changesControl);
        var forkOffer = await CompleteCast(fork, forkPrompts, await Next(forkPrompts), []);
        await Resolve(fork, forkPrompts, forkOffer);
        fork.Seats[2].Zones.Battlefield.CardsView.Should().Contain(card => card.InstanceId == anthem);
        AssertAffected(live, changesControl, anthem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheEarlierSeatCanLeaveDuringTheSecondChoice(bool changesControl)
    {
        using var live = Position(changesControl);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await FirstTarget(live, prompts);
        var (stone, _, anthem) = Targets(live, changesControl);
        await Answer(live, prompts, first, new ChooseTargetsCommand([stone]));

        await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);
        var renewed = await Next(prompts);
        renewed.Candidates!.Select(card => card.InstanceId).Should().Equal(anthem);
        var priority = await CompleteCast(live, prompts, renewed, [anthem]);
        ((Spell)live.LiveStack.Top!).ChosenTargets.Cast<ICard>().Select(card => card.InstanceId).Should().Equal(anthem);
        await Resolve(live, prompts, priority);
        AssertAffected(live, changesControl, anthem);
    }

    private static void AssertAffected(GameFacade game, bool changesControl, Guid id)
    {
        if (!changesControl)
        {
            game.Seats[2].Zones.Graveyard.CardsView.Should().Contain(card => card.InstanceId == id);
            return;
        }
        var taken = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.CardsView,
            card => card.InstanceId == id));
        Assert.Same(game.Alice, taken.Controller);
        Assert.Same(game.Seats[2], taken.Owner);
        Assert.True(taken.HasEffectiveKeyword("Haste"));
    }

    private static GameFacade Position(bool changesControl)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repository = EmbeddedCardRepository.Shared;
        var initial = changesControl ? new string[][]
        {
            ["Mass Mutiny", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"],
            ["Grizzly Bears", "Llanowar Elves"],
            ["Hill Giant"],
            [],
        } : new string[][]
        {
            [CardName, "Swamp", "Mountain"],
            ["Mind Stone", "Ornithopter"],
            ["Glorious Anthem"],
            [],
        };
        ICard Shell(string name) => DeckCardShellBuilder.Build(repository.GetByName(name)!);
        var seats = initial.Select((cards, i) => new SeatSetup($"Player {i + 1}",
            cards.Concat(Enumerable.Repeat("Island", 16)).Select(Shell).ToList())).ToList();
        var game = GameFacade.Create(new GameSetup(seats, repository, new GameOptions
        {
            UnprovedCardsArePlayable = true,
            DefinitionOverrides = changesControl ? null : new Dictionary<string, CardDefinition>
                { [CardName] = PerOpponentRemovalInAGameTests.Definition(CardName, "{B}{R}") },
        }));
        foreach (var player in game.Seats)
            foreach (var card in player.Zones.Library.CardsView.Where(card => card.Name != "Island").ToArray())
                game.Place(player, card, card.Name is CardName or "Mass Mutiny" ? ZoneType.Hand : ZoneType.Battlefield);
        return game;
    }

    private static (Guid First, Guid Other, Guid Last) Targets(GameFacade game, bool changesControl) => changesControl
        ? (Find(game, 1, "Grizzly Bears"), Find(game, 1, "Llanowar Elves"), Find(game, 2, "Hill Giant"))
        : (Find(game, 1, "Mind Stone"), Find(game, 1, "Ornithopter"), Find(game, 2, "Glorious Anthem"));

    private static Guid Find(GameFacade game, int seat, string name) =>
        game.Seats[seat].Zones.Battlefield.CardsView.Single(card => card.Name == name).InstanceId;

    private static async Task<PromptDto> FirstTarget(GameFacade game, Channel<PromptDto> prompts)
    {
        var spell = game.Alice.Zones.Hand.CardsView.Single(card => card.Name is CardName or "Mass Mutiny");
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
        var before = Fingerprint(game);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => game.SubmitAsync(
            new ChooseTargetsCommand(targets) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound));
        game.Log.Actions.Should().HaveCount(count);
        Fingerprint(game).Should().Be(before);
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
        return Fingerprint(game);
    }

    private static async Task<(string Fingerprint, List<string> Events)> ResolveWithEvents(
        GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var events = new List<string>();
        using var subscription = game.Subscribe(e => events.Add(e.Type));
        return (await Resolve(game, prompts, prompt), events);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<GameFacade> Restore(GameSnapshot snapshot, Channel<PromptDto> prompts, bool changesControl)
    {
        return await GameFacade.FromSnapshot(snapshot, () => Position(changesControl),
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
