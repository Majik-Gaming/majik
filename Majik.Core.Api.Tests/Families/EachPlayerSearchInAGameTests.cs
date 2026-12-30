using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Each player may search their library for …" (CR 101.4, 608.2d, 701.23): each player in turn order chooses whether to
/// search, and what a player who declines has is a library nobody looked through and nobody shuffled (CR 701.24).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class EachPlayerSearchInAGameTests
{
    private const string Explorer = "Veteran Explorer";

    [Fact]
    public async Task AnExplorerDies_APlayerWhoDeclinesNeitherLooksNorShuffles()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Bob, "Island", ZoneType.Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueLibraryPick(options => options[0]);
        game.Script(game.Bob).QueueLibraryPick(_ => null);

        Kill(game, (Permanent)game.Place(game.Alice, Explorer));
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty("a player who declines sees nothing of the library");
        shuffled.Select(e => e.Player).Should().Equal(game.Bob);
        game.Bob.Zones.Battlefield.GetCards().Select(card => card.Name).Should().Equal("Island");
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
    }

    // CR 701.23b, 701.24a: who searches and takes nothing has still searched, so shuffles. The lands every player found
    // enter at one moment (CR 603.2c, 608.2e).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryPlayerWhoSearchesShuffles_AndAllFoundLandsEnterTogether(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var shuffled = game.Record<LibraryShuffledEvent>();
        var together = game.Record<CardsMovedTogetherEvent>();
        var empty = game.Players[^1];
        foreach (var player in game.Players)
        {
            game.Place(player, "Forest", ZoneType.Library);
            game.Place(player, "Plains", ZoneType.Library);
            game.Place(player, "Scrubland", ZoneType.Library);
            game.Script(player).QueueYesNo(true);
            var takes = !ReferenceEquals(player, empty);
            game.Script(player).QueueLibraryPick(options => takes ? options[0] : null);
            game.Script(player).QueueLibraryPick(options => takes ? options[0] : null);
        }

        Kill(game, (Permanent)game.Place(game.Alice, Explorer));
        together.Clear();
        await game.ResolveAsync();

        shuffled.Select(e => e.Player).Should().Equal(game.Players, "in turn order, the empty-handed one too");
        together.Should().ContainSingle().Which.Moves.Moves.Should().HaveCount(2 * (seats - 1));
        foreach (var player in game.Players)
        {
            player.Zones.Battlefield.GetCards().ToList().Should().HaveCount(ReferenceEquals(player, empty) ? 0 : 2)
                .And.NotContain(card => card.Name == "Scrubland", "a nonbasic land is no basic land card");
        }
    }

    // CR 101.4, 101.4a, 701.20a: a later player chooses without knowing which card an earlier one found.
    [Fact]
    public async Task WhatEachPlayerFoundIsRevealedOnlyOnceTheLastHasChosen()
    {
        using var floor = TestGame.AtLeastSeats(3);
        using var game = new TestGame();
        var revealed = game.Record<CardRevealedEvent>();
        var revealedAtEachPick = new List<int>();
        foreach (var player in game.Players)
        {
            game.Place(player, "Forest", ZoneType.Library);
            game.Script(player).QueueYesNo(true);
            game.Script(player).QueueLibraryPick(options =>
            {
                revealedAtEachPick.Add(revealed.Count);
                return options[0];
            });
        }

        game.Enter(game.Alice, "Jungle Wayfinder");
        await game.ResolveAsync();

        revealedAtEachPick.Should().Equal(Enumerable.Repeat(0, game.Players.Count));
        revealed.Select(e => e.Card.Owner).Should().Equal(game.Players);
        game.Players.Should().OnlyContain(player => player.Zones.Hand.Count == 1);
    }

    [Theory]
    [InlineData(Explorer, "Search your library for up to two basic land cards and put them onto the battlefield?")]
    [InlineData("Old-Growth Dryads", "Search your library for a basic land card and put it onto the battlefield tapped?")]
    public async Task TheQuestionSaysWhatThePlayerMaySearchFor(string name, string question)
    {
        using var game = new TestGame();
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Bob).QueueYesNo(false);

        var card = (Permanent)game.Enter(game.Alice, name);
        if (name == Explorer) Kill(game, card);
        await game.ResolveAsync();

        game.Script(game.Bob).YesNoAsked.Should().Equal(question);
        game.Script(game.Alice).YesNoAsked.Should().HaveCount(name == Explorer ? 1 : 0, "\"each opponent\" leaves its controller out");
    }

    // CR 800.4a: a player who leaves while choosing finds nothing; the players after them are still asked.
    [Fact]
    public async Task APlayerWhoLeavesDuringTheirSearchDoesNotStopTheOthers()
    {
        using var table = Table();
        await table.Facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(5));
        var asked = new List<string>();

        while (await table.NextAsync() is { } prompt)
        {
            if (IsPick(prompt)) asked.Add(table.Facade.Seats.Single(seat => seat.Id == prompt.PlayerId).Name);
            if (IsPick(prompt) && prompt.PlayerId == table.Facade.Seats[1].Id)
                await table.Facade.ConcedeAsync(prompt.PlayerId);
            else
                await table.AnswerAsync(prompt);
        }

        asked.Should().Equal(table.Facade.Seats.Select(seat => seat.Name));
        table.Facade.Seats[1].HasLost.Should().BeTrue();
        table.Together.Should().ContainSingle().Which.Should().Be(3, "the three who stayed take their lands as one event");
    }

    // A game saved while a later player looks through their library goes on from the same question to the same end.
    [Fact]
    public async Task AGameSavedInTheMiddleOfTheSearchGoesOnFromThere()
    {
        const int seed = 7474;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Table();
        await live.Facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var waiting = await live.NextAsync();
        while (!(IsPick(waiting!) && waiting!.PlayerId == live.Facade.Seats[2].Id))
        {
            await live.AnswerAsync(waiting!);
            waiting = await live.NextAsync();
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.Facade.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        SearchTable? again = null;
        using var replay = await GameFacade.FromSnapshot(saved, () => Table().Facade, facade => again = new SearchTable(facade))
            .WaitAsync(HangGuard.Bound);
        var restored = await again!.LastAsync();

        again.Fingerprint().Should().Be(live.Fingerprint());
        restored.PlayerId.Should().Be(waiting!.PlayerId);
        restored.Candidates!.Select(card => card.InstanceId).Should().Equal(waiting.Candidates!.Select(card => card.InstanceId));
        await live.FinishAsync(waiting);
        await again.FinishAsync(restored);
        again.Fingerprint().Should().Be(live.Fingerprint());
        live.Together.Should().Equal(4);
        again.Together.Should().Equal(4);
    }

    private static bool IsPick(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand));

    private static SearchTable Table() => new(LiveTable.Create(
        new Seat(Hand: ["Jungle Wayfinder"], Battlefield: ["Forest", "Forest", "Forest"], Library: ["Forest", "Plains"], Wastes: 8),
        new Seat(Library: ["Island"], Wastes: 8), new Seat(Library: ["Swamp"], Wastes: 8),
        new Seat(Library: ["Mountain"], Wastes: 8)).Facade);

    /// <summary>A four-seat game in which Alice casts Jungle Wayfinder and every question is answered with yes and the
    /// first card.</summary>
    private sealed class SearchTable : IDisposable
    {
        private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();
        private readonly IDisposable _subscription;

        public SearchTable(GameFacade facade)
        {
            Facade = facade;
            facade.EventBus.Subscribe<CardsMovedTogetherEvent>(e =>
            {
                if (e.Moves.Moves.All(move => move.ToZone == ZoneType.Hand)) Together.Add(e.Moves.Moves.Count);
            });
            _subscription = facade.SubscribePrompts(prompt => _prompts.Writer.TryWrite(prompt));
        }

        public GameFacade Facade { get; }

        /// <summary>How many cards each event put into hands at one time.</summary>
        public List<int> Together { get; } = [];

        public string Fingerprint() => StateFingerprint.Of(
            Facade.Seats, Facade.LiveStack, Facade.Triggers.PendingCount, includeStackIdentity: true);

        /// <summary>The next question, or null once the game is over.</summary>
        public async Task<PromptDto?> NextAsync()
        {
            var read = _prompts.Reader.ReadAsync().AsTask();
            var first = await Task.WhenAny(read, Facade.FullGameTask!).WaitAsync(HangGuard.Bound);
            return first == read ? await read : null;
        }

        /// <summary>The question a restored game waits on.</summary>
        public async Task<PromptDto> LastAsync()
        {
            var last = await NextAsync();
            while (_prompts.Reader.TryRead(out var later)) last = later;
            return last!;
        }

        public async Task FinishAsync(PromptDto? prompt)
        {
            while (prompt is not null
                && !(prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && Facade.LiveStack.IsEmpty))
            {
                await AnswerAsync(prompt);
                prompt = await NextAsync();
            }
        }

        public Task AnswerAsync(PromptDto prompt)
        {
            bool Asks(string command) => prompt.ExpectedKinds.Contains(command);
            GameCommand answer =
                Asks(nameof(PassPriorityCommand)) ? Wayfinder(prompt) ?? new PassPriorityCommand()
                : Asks(nameof(ChooseYesNoCommand)) ? new ChooseYesNoCommand(true)
                : Asks(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : IsPick(prompt) ? new ChooseLibraryPickCommand(prompt.Candidates?.FirstOrDefault()?.InstanceId)
                : SnapshotReplayTests.NextCommand(Facade, prompt)!;
            return Facade.SubmitAsync(answer with { PlayerId = prompt.PlayerId });
        }

        private GameCommand? Wayfinder(PromptDto prompt) =>
            prompt.PlayerId == Facade.Alice.Id && Facade.ActivePlayerId == prompt.PlayerId && Facade.LiveStack.IsEmpty
                && Facade.CurrentPhase == StepStateType.PreCombatMain
                && Facade.Alice.Zones.Hand.GetCards().FirstOrDefault(card => card.Name == "Jungle Wayfinder") is { } card
                ? new CastSpellCommand(card.InstanceId, [], null, null)
                : null;

        public void Dispose()
        {
            _subscription.Dispose();
            Facade.Dispose();
        }
    }

    private static void Kill(TestGame game, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }
}
