using System.Text.Json;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ActivatedRevealDamageInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task DepartureWhileDredgeWaitsKeepsTheRevealedValueButChangesTheCandidates(int seats)
    {
        using var game = new TestGame(new(Deck: [.. Enumerable.Repeat("Forest", 6)]), new(Deck: ["Air Elemental"]),
            seats >= 3 ? new(Deck: ["Forest"]) : null, dave: seats == 4 ? new(Deck: ["Wall of Stone"]) : null, seed: Seed);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var agent = new WaitingDredge();
        game.SetAgent(game.Alice, agent);
        var reveals = game.Record<CardRevealedEvent>();
        var hits = game.Record<DamageDealtEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var random = GameRandomRegistry.ForPublic(game.Alice);

        Assert.True(await Activate(game, game.Alice, source));
        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(agent.Asked.Task, await Task.WhenAny(agent.Asked.Task, resolving).WaitAsync(HangGuard.Bound));
            Assert.Equal(seats, reveals.Count);
            Assert.Empty(draws);
            Assert.False(random.HasDrawn);
            game.Game.Leave(game.Bob, LeaveReason.Conceded);
        }
        finally
        {
            agent.Continue.TrySetResult(true);
        }
        await resolving.WaitAsync(HangGuard.Bound);

        Assert.DoesNotContain(draws, draw => draw.Player == game.Alice || draw.Player == game.Bob);
        Assert.Equal(seats == 4, random.HasDrawn);
        if (seats == 2)
        {
            Assert.Empty(hits);
        }
        else
        {
            Assert.Equal(ZoneType.Hand, imp.Zone);
            var hit = Assert.Single(hits);
            Assert.Equal(5, hit.Amount);
            Assert.Same(game.Players[seats == 3 ? 2 : 2 + new GameRandom(Seed).Next(2)], hit.TargetPlayer);
        }
    }

    [Fact]
    [SecondEffectCase]
    public async Task DepartureBeforeResolutionRemovesThatLibraryFromTheReveal()
    {
        using var game = new TestGame(new(Deck: ["Forest"]), new(Deck: ["Air Elemental"]), new(Deck: ["Grizzly Bears"]));
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        var hits = game.Record<DamageDealtEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        Assert.True(await Activate(game, game.Alice, source));
        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.Equal(new[] { game.Alice, game.Carol }, reveals.Select(reveal => reveal.Player));
        var hit = Assert.Single(hits);
        Assert.Same(game.Carol, hit.TargetPlayer);
        Assert.Equal(2, hit.Amount);
        Assert.False(GameRandomRegistry.ForPublic(game.Alice).HasDrawn);
    }

    [Fact]
    public async Task NestedForksPlayTheAbilityWithoutSpendingTheParentsRandomness()
    {
        var stock = new TestSeat(Deck: ["Grizzly Bears", "Air Elemental", "Forest"]);
        using var game = new TestGame(stock, stock, stock, dave: stock, seed: Seed);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);

        // An activated ability on the stack is not copied for any card yet (project item 348858218), so each copy activates.
        var fork = SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        foreach (var copy in new[] { nested, fork })
        {
            using var scope = copy.Driver.Open();
            var ability = Assert.Single(((Permanent)copy.State.CardMap[source.InstanceId]).Abilities.OfType<ActivatedAbility>());
            Assert.True(await copy.Driver.ActAsync(copy.State.Players[0], new PriorityAction.ActivateAbility(ability, [])));
            await copy.Driver.PriorityRoundAsync();
        }

        Assert.False(source.IsTapped);
        Assert.False(GameRandomRegistry.ForPublic(game.Alice).HasDrawn);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
        Assert.True(await Activate(game, game.Alice, source));
        await game.ResolveAsync();
        Assert.Equal(game.Players.Select(p => p.LifeTotal), fork.State.Players.Select(p => p.LifeTotal));
        Assert.Equal(game.Players.Select(p => p.LifeTotal), nested.State.Players.Select(p => p.LifeTotal));
        Assert.Equal(18, game.Players[1 + new GameRandom(Seed).Next(3)].LifeTotal);
    }

    [Fact]
    public async Task FiveSeatsCanResolveOneHundredBatchesWithoutLeavingRevealGrants()
    {
        var stock = new TestSeat(Life: 200, Deck: [.. Enumerable.Repeat("Grizzly Bears", 101)]);
        using var game = new TestGame(stock, stock, stock, dave: stock, erin: stock, seed: Seed);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        var hits = game.Record<DamageDealtEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        for (var i = 0; i < 100; i++)
        {
            Assert.True(await Activate(game, game.Alice, source));
            await game.ResolveAsync();
            source.Untap();
        }

        Assert.Equal(500, reveals.Count);
        Assert.Equal(100, hits.Count);
        Assert.All(hits, hit => Assert.Equal(2, hit.Amount));
        Assert.All(reveals, reveal => Assert.False(HiddenZoneReveals.HasGrants(reveal.Card)));
        Assert.Equal(600, game.Players.Skip(1).Sum(player => player.LifeTotal));
    }

    [Fact]
    public async Task SavingAPendingActivationAndReplayingKeepsTheRandomRecipient()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Alexander);
        var hits = new List<DamageDealtEvent>();
        live.Game.Services.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        GameSnapshot? saved = null;
        var activated = false;
        await table.RunAsync(prompt =>
        {
            if (!activated && prompt.LegalActions?.ActivatableAbilities.Any(ability => ability.PermanentInstanceId == source.InstanceId) == true)
            {
                activated = true;
                return new ActivateAbilityCommand(source.InstanceId, Assert.Single(source.Abilities.OfType<ActivatedAbility>()).Id);
            }

            if (saved is null && live.LiveStack.Top is StackActivation)
                saved = live.SaveSnapshot();
            return null;
        });
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        var hit = Assert.Single(hits);
        Assert.Equal(5, hit.Amount);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayHits = new List<DamageDealtEvent>();
        using var restored = await GameFacade.FromSnapshot(RoundTrip(live.SaveSnapshot()), () => Position().Facade,
            facade => facade.Game.Services.EventBus.Subscribe<DamageDealtEvent>(replayHits.Add)).WaitAsync(HangGuard.Bound);
        Assert.Equal(hit.TargetInstanceId, Assert.Single(replayHits).TargetInstanceId);
        Assert.Equal(Fingerprint(live), Fingerprint(restored));

        using var pendingIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var pending = await GameFacade.FromSnapshot(RoundTrip(saved), () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.IsType<StackActivation>(pending.LiveStack.Top);
        Assert.All(pending.Seats, seat => Assert.Equal(20, seat.LifeTotal));

        static LiveTable Position()
        {
            var highCards = Enumerable.Repeat("Air Elemental", 24).ToArray();
            var position = LiveTable.Create(new Seat(Battlefield: [Alexander]), new Seat(Library: highCards), new Seat(), new Seat());
            position.Seed = Seed;
            position.KeepOpeningHands = true;
            return position;
        }

        static GameSnapshot RoundTrip(GameSnapshot snapshot) =>
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
    }

    [Theory]
    [InlineData(false, "Forest")]
    [InlineData(true, "Forest")]
    [InlineData(false, "Air Elemental")]
    [InlineData(true, "Air Elemental")]
    public async Task BothBotsPreserveCombatAndChooseTheEndStepWithoutReadingHiddenCards(bool shipped, string hiddenTop)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]), new(Deck: [hiddenTop, "Forest"]));
        var source = (Permanent)game.Place(game.Alice, Alexander);
        IPlayerAgent bot = shipped ? BotSeat.Create(game.Alice, "Default", Seed, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.False(GameRandomRegistry.ForPublic(game.Alice).HasDrawn);
        Assert.False(source.IsTapped);

        game.SetTurn(game.Bob, StepStateType.End);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.True(source.IsTapped);
        Assert.Equal(hiddenTop == "Forest" ? 20 : 15, game.Bob.LifeTotal);
    }

    /// <summary>Everything untaps as the bot's turn begins (CR 502.3). Tapped at an earlier end step, the creature could not
    /// block for the players in between.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtFourSeatsBothBotsKeepTheBlockerUntilTheEndStepBeforeTheirOwnTurn(bool shipped)
    {
        var stock = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(stock, stock, stock, dave: stock);
        var source = (Permanent)game.Place(game.Alice, Alexander);
        IPlayerAgent bot = shipped ? BotSeat.Create(game.Alice, "Default", Seed, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());
        game.SetAgent(game.Alice, bot);
        foreach (var other in new[] { game.Bob, game.Carol })
        {
            game.SetTurn(other, StepStateType.End);
            Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        }

        game.SetTurn(game.Players[3], StepStateType.End);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, action.Ability.Source);
    }

    private sealed class WaitingDredge : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Assert.Equal("Stinkweed Imp", sourceCardName);
            Asked.TrySetResult();
            return Continue.Task.WaitAsync(ct);
        }
    }
}
