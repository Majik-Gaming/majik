using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RevealTopBatchInAGameTests
{
    [Fact]
    public async Task ADepartureWhileDredgeWaitsSkipsThatDrawAndKeepsTheRevealedValue()
    {
        using var game = new TestGame(new(Deck: [.. Enumerable.Repeat("Forest", 6)]),
            new(Deck: ["Air Elemental", "Forest"]), new(Deck: ["Forest"]));
        var departure = game.Bob.Zones.Library.CardsView[0];
        var aliceTop = game.Alice.Zones.Library.CardsView[0];
        game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var agent = new WaitingDredge();
        game.SetAgent(game.Alice, agent);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(DrawEach(), GainCount(), GainMaximum()))));

        var resolution = game.ResolveAsync();
        try
        {
            Assert.Same(agent.Asked.Task, await Task.WhenAny(agent.Asked.Task, resolution).WaitAsync(HangGuard.Bound));
            Assert.True(SeatCardView.Of(game.Bob, aliceTop).MayKnowFace);
            var fork = GameStateCloner.Clone(game.Players);
            var nested = GameStateCloner.Clone(fork.Players);
            Assert.False(SeatCardView.Of(nested.Players[1], nested.CardMap[aliceTop.InstanceId]).MayKnowFace);
            Assert.True(SeatCardView.Of(game.Bob, aliceTop).MayKnowFace);
            game.Game.Leave(game.Bob, LeaveReason.Conceded);
        }
        finally
        {
            agent.Answer.TrySetResult(true);
        }

        await resolution.WaitAsync(HangGuard.Bound);
        Assert.True(game.Bob.HasLost);
        Assert.Contains(reveals, e => e.Card == departure);
        Assert.Same(game.Carol, Assert.Single(draws).Player);
        Assert.Equal(26, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task AFacadeSaveAtTheDredgePromptReplaysTheScopedResult()
    {
        const int seed = 6601;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == SpellName);
        for (var attempt = 0; prompt.YesNoView?.Question.StartsWith("Dredge", StringComparison.Ordinal) != true; attempt++)
        {
            Assert.True(attempt < 50);
            var command = prompt.PlayerId == live.Alice.Id && spell.Zone == ZoneType.Hand
                && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand))
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(snapshot, ReplayPosition,
            facade => facade.SubscribePrompts(next => restoredPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var replayPrompt = await Next(restoredPrompts);
        while (restoredPrompts.Reader.TryRead(out var later)) replayPrompt = later;

        Assert.Equal(prompt.YesNoView, replayPrompt.YesNoView);
        Assert.Equal(live.LiveStack.CurrentlyResolving!.Id, restored.LiveStack.CurrentlyResolving!.Id);
        await Answer(live, prompts, prompt, new ChooseYesNoCommand(true));
        await Answer(restored, restoredPrompts, replayPrompt, new ChooseYesNoCommand(true));

        Assert.Equal(26, live.Alice.LifeTotal);
        Assert.Equal(26, restored.Alice.LifeTotal);
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true),
            StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount, includeStackIdentity: true));
        Assert.Contains(restored.Bob.Zones.Hand.CardsView, card => card.Name == "Stinkweed Imp");
    }

    [Fact]
    public async Task FiveSeatsAndOneHundredResolutionsLeaveNoSightGrantsBehind()
    {
        var stock = new TestSeat(Deck: ["Grizzly Bears", "Forest"]);
        using var game = new TestGame(stock, stock, stock, dave: new(), erin: stock);
        var fixture = DefinitionBuild.Build(Definition(Reveal(GainCount())), game.Alice);
        game.Place(game.Alice, fixture, ZoneType.Hand);
        var revealed = game.Record<CardRevealedEvent>();

        for (var i = 0; i < 100; i++)
        {
            Assert.True(await game.CastAsync(game.Alice, fixture));
            await game.ResolveAsync();
            game.Services.Zones.MoveCardTo(fixture, ZoneType.Hand);
        }

        Assert.Equal(400, revealed.Count);
        Assert.Equal(420, game.Alice.LifeTotal);
        Assert.All(revealed, e =>
        {
            Assert.Equal(ZoneType.Library, e.Card.Zone);
            Assert.False(HiddenZoneReveals.HasGrants(e.Card));
        });
        Assert.False(game.Players[3].HasLost);
    }

    [Fact]
    public async Task ARealBotAnswersDredgeTheSameWayWithDifferentHiddenCards()
    {
        Assert.Equal(await Play("Forest"), await Play("Mountain"));

        static async Task<bool> Play(string hidden)
        {
            using var game = new TestGame(new(Deck: ["Forest"]), new(Deck: ["Air Elemental", .. Enumerable.Repeat(hidden, 6)]),
                seed: 66);
            var imp = game.Place(game.Bob, "Stinkweed Imp", ZoneType.Graveyard);
            var decisions = new DecisionLog();
            decisions.Attach(game.Game);
            game.SetAgent(game.Bob, Majik.Bot.BotSeat.Create(game.Bob, "Dredge fixture", seed: 66));
            var reveals = game.Record<CardRevealedEvent>();
            var publicRandom = GameRandomRegistry.ForPublic(game.Alice);
            Assert.False(publicRandom.HasDrawn);

            await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(DrawEach(), GainMaximum()))));
            await game.ResolveAsync();

            Assert.Equal(new[] { "Forest", "Air Elemental" }, reveals.Select(e => e.Card.Name));
            Assert.False(publicRandom.HasDrawn);
            Assert.Equal(25, game.Alice.LifeTotal);
            var dredge = Assert.Single(decisions.Entries, e => e.Decision is YesNo && e.Decision.Context.SourceName == imp.Name);
            Assert.Same(game.Bob, dredge.Decision.For);
            var accepted = Assert.IsType<bool>(dredge.Answer);
            Assert.Equal(accepted ? ZoneType.Hand : ZoneType.Graveyard, imp.Zone);
            return accepted;
        }
    }

    private static GameFacade ReplayPosition()
    {
        var repo = EmbeddedCardRepository.Shared;
        SeatSetup Seat(string name, string baseCard) => new(name,
            Enumerable.Range(0, 24).Select(_ => DeckCardShellBuilder.Build(repo.GetByName(baseCard)!)).ToArray());
        var facade = GameFacade.Create(new GameSetup([Seat("Alice", "Forest"), Seat("Bob", "Air Elemental")], repo, new GameOptions()));
        facade.Game.Place(facade.Alice, DefinitionBuild.Build(Definition(), facade.Alice), ZoneType.Hand);
        facade.Game.Place(facade.Bob, facade.Game.CreateCard(facade.Bob, "Stinkweed Imp"), ZoneType.Graveyard);
        return facade;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private sealed class WaitingDredge : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Assert.Equal("Stinkweed Imp", sourceCardName);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
