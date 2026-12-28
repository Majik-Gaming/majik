using System.Diagnostics;
using System.Text.Json;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticFlashbackGrantInAGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task SacrificingLierToPayTheSpellsOrdinaryAdditionalCostKeepsTheCast()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var source = game.Enter(you, Lier);
        var card = game.Place(you, "Village Rites", ZoneType.Graveyard);
        game.AddMana(you, "{B}");
        var offer = Assert.Single(Offers(game, you, card));
        Assert.True(await game.ActAsync(you, offer));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Stack, card.Zone);
        await game.ResolveAsync();
        Assert.Equal(2, you.Zones.Hand.Count);
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    [Fact]
    public async Task CopyingAFlashbackSpellDoesNotMoveTheOriginalBeforeItResolves()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        game.Enter(you, Return);
        var original = game.Place(you, Instant, ZoneType.Graveyard);
        var copy = game.Place(game.Bob, "Twincast", ZoneType.Hand);
        game.AddMana(you, "{1}{W}");
        game.AddMana(game.Bob, "{U}{U}");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, original))));
        Assert.True(await game.CastAsync(game.Bob, copy, game.Services.Stack.Top!));
        await game.ResolveAsync();
        Assert.Equal(23, you.LifeTotal);
        Assert.Equal(23, game.Bob.LifeTotal);
        Assert.Same(original, Assert.Single(you.Zones.Exile.CardsView));
        Assert.Empty(game.Bob.Zones.Exile.CardsView);
    }

    [Theory]
    [InlineData(Lier)]
    [InlineData(Return)]
    public async Task AFlashbackCommandReplaysAtFourSeatsAndItsSourceWorksInNestedForks(string provider)
    {
        LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Battlefield: [provider, "Plains", "Plains", "Plains"], Graveyard: [Instant]),
                new Seat(Battlefield: [Tax]), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        var table = Position();
        using var game = table.Facade;
        var instant = table.In(table.Alice, ZoneType.Graveyard, Instant);
        GameSnapshot? saved = null;
        GameSnapshot? pending = null;
        await table.RunAsync(prompt =>
        {
            if (instant.Zone == ZoneType.Stack) pending ??= game.SaveSnapshot();
            if (instant.Zone == ZoneType.Exile)
            {
                saved ??= game.SaveSnapshot();
                return null;
            }
            var option = prompt.LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == instant.InstanceId
                && o.Id == CastOptions.StaticFlashbackId);
            return option is null ? null : LiveTable.Cast(instant) with { CastOptionId = option.Id };
        });
        Assert.Empty(table.Problems);
        Assert.Equal(23, table.Alice.LifeTotal);
        using var pendingReplay = await GameFacade.FromSnapshot(RoundTrip(pending), () => Position().Facade)
            .WaitAsync(HangGuard.Bound);
        Assert.Equal(20, pendingReplay.Alice.LifeTotal);
        Assert.True(Assert.IsType<Spells.Spell>(pendingReplay.Game.Services.Stack.Top).ExileWhenLeavesStack);

        using var replay = await GameFacade.FromSnapshot(RoundTrip(saved), () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(23, replay.Alice.LifeTotal);
        Assert.Contains(replay.Alice.Zones.Exile.CardsView, card => card.Name == Instant);

        var fork = Fork(replay.Game);
        var nested = Fork(fork.Game);
        var owner = nested.Game.PlayersAsSetUp[0];
        var source = Assert.Single(owner.Zones.Battlefield.CardsView, card => card.Name == provider);
        var instantInFork = Assert.IsAssignableFrom<Card>(Assert.Single(owner.Zones.Exile.CardsView, card => card.Name == Instant));
        nested.Driver.SetPosition(owner, 2, Majik.Core.StateMachine.StepStateType.PreCombatMain);
        using (nested.Game.EnterScope())
        {
            nested.Game.Services.Zones.MoveCard(instantInFork, ZoneType.Exile, ZoneType.Graveyard);
            Assert.Single(CastOptions.Granted(instantInFork, owner, nested.Driver.ContextFor(owner)));
            nested.Game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard);
            Assert.Empty(CastOptions.Granted(instantInFork, owner, nested.Driver.ContextFor(owner)));
        }
        Assert.Contains(replay.Alice.Zones.Battlefield.CardsView, card => card.Name == provider);
        Assert.Contains(fork.Game.PlayersAsSetUp[0].Zones.Battlefield.CardsView, card => card.Name == provider);
    }

    [Fact]
    public void ACopyKeepsTheGrantAfterTheOriginalLeaves()
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Enter(game.Alice, Lier);
        var you = game.Carol;
        var copy = Assert.Single(TokenFactory.CreateCopies(source, you, zones: game.Services.Zones));
        var card = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        Assert.Single(Offers(game, you, card));
        game.Leave(source, ZoneType.Exile);
        Assert.Single(Offers(game, you, card));
        game.Leave(copy, ZoneType.Exile);
        Assert.Empty(Offers(game, you, card));
    }

    [Fact]
    public void FourProvidersGiveOneOwnManaRouteAndTheIdleReadAllocatesNothing()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var graveyard = Enumerable.Range(0, 100).Select(_ => game.Place(you, Instant, ZoneType.Graveyard)).ToArray();
        var context = game.Context(you);
        var (zero, idleBytes, idleTicks) = Measure(budget: 0);
        Assert.Equal(0, zero);

        // Four enchantments grant the same price and supply a single equivalent way to cast.
        var sources = Enumerable.Range(0, 4).Select(_ => game.Enter(you, Return)).ToArray();
        var (offered, activeBytes, activeTicks) = Measure();
        Assert.Equal(1000, offered);

        foreach (var source in sources) game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(0, ReadAll());
        output.WriteLine($"100 graveyard cards, ten reads: zero providers {idleBytes} bytes / {idleTicks} CPU ticks; "
            + $"four providers {activeBytes} bytes / {activeTicks} CPU ticks.");

        int ReadAll()
        {
            var ways = 0;
            foreach (var card in graveyard) ways += CastOptions.Granted(card, you, context).Count();
            return ways;
        }

        (int Count, long Bytes, long Ticks) Measure(long? budget = null)
        {
            using var process = Process.GetCurrentProcess();
            var ticks = process.TotalProcessorTime.Ticks;
            var count = 0;
            var samples = AllocationMeasurement.MeasureBytes(() =>
            {
                count = 0;
                for (var i = 0; i < 10; i++) count += ReadAll();
            });
            return (count, budget is long limit ? samples.AtMost(limit) : samples.ObservedBytes,
                process.TotalProcessorTime.Ticks - ticks);
        }
    }

    [Fact]
    public async Task AnOpposingProviderLeavingTheGameWithdrawsOnlyThatProvidersGrant()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var other = game.Carol;
        var lost = game.Enter(other, Return);
        game.Enter(you, Lier);
        var card = game.Place(you, Instant, ZoneType.Graveyard);
        var theirs = game.Place(other, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        game.AddMana(other, "{1}{W}");
        game.SetTurn(other);
        Assert.Single(Offers(game, other, theirs));

        game.Game.Leave(other, Game.LeaveReason.Conceded);
        Assert.False(other.IsInGame);
        Assert.DoesNotContain(lost, other.Zones.Battlefield.CardsView);
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, card))));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    private static GameSnapshot RoundTrip(GameSnapshot? snapshot) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(snapshot)))!;

    private static SandboxGame Fork(Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(89), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}
