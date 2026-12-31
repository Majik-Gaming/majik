using System.Reflection;
using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the player who looked still knows after others act, and what happens when a player leaves at the question
/// (CR 400.7, 401.4, 701.20e, 800.4a).</summary>
[OwnCardRows("what a seat still knows after others act, players who leave at the question, and counts and libraries of 0 to 3")]
public sealed class TopOrderMemoryTests
{
    private const string Hidden = "(hidden)";
    private static readonly string[] Deck = ["Wastes", "Island", "Forest", "Memnite", "Plains", "Swamp", "Sol Ring", "Mountain"];

    private static TestGame Table() => new(new TestSeat(Deck: ["Wastes", "Island", "Forest"]), new TestSeat(Deck: Deck),
        carol: new(Deck: ["Wastes"]), dave: new(Deck: ["Wastes"]));

    [Theory]
    [InlineData("Brainstorm", new[] { Hidden, Hidden, "Memnite", "Plains", Hidden })]
    [InlineData("Opt", new[] { "Island", "Forest", "Memnite", "Plains", Hidden })]
    [InlineData("Opt, bottom", new[] { "Forest", "Memnite", "Plains", Hidden, Hidden })]
    [InlineData("Thought Scour", new[] { "Memnite", "Plains", Hidden, Hidden, Hidden })]
    [InlineData("Natural Selection", new[] { Hidden, Hidden, Hidden, "Memnite", "Plains" })]
    [InlineData("Natural Selection, shuffle", new[] { Hidden, Hidden, Hidden, Hidden, Hidden })]
    public async Task OnlyTheCardsThatWereTouchedAreForgotten(string what, string[] known)
    {
        using var game = Table();
        game.Script(game.Alice).QueueYesNo(false);
        await ScenarioKit.Cast(game, game.Alice, "Visions", "W", game.Bob);
        await game.ResolveAsync();
        Assert.Equal(["Wastes", "Island", "Forest", "Memnite", "Plains", Hidden], Seen(game, game.Alice).Take(6));

        var name = what.Split(',')[0];
        switch (name)
        {
            case "Brainstorm":
                await ScenarioKit.Cast(game, game.Bob, name, "U");
                break;
            case "Opt":
                game.Script(game.Bob).QueueScryDecision(what == "Opt"
                    ? new ScryAction.ScryDecision([], [game.Bob.Zones.Library.CardsView[0]])
                    : new ScryAction.ScryDecision([game.Bob.Zones.Library.CardsView[0]], []));
                await ScenarioKit.Cast(game, game.Bob, name, "U");
                break;
            case "Thought Scour":
                await ScenarioKit.Cast(game, game.Bob, name, "U", game.Bob);
                break;
            default:
                game.Script(game.Carol).QueueChoice(options => [.. options.Reverse()]);
                game.Script(game.Carol).QueueYesNo(what != name);
                await ScenarioKit.Cast(game, game.Carol, name, "G", game.Bob);
                break;
        }
        await game.ResolveAsync();

        Assert.Equal(known, Seen(game, game.Alice).Take(5));
        // What the seat is shown is always true.
        foreach (var (shown, card) in Seen(game, game.Alice).Zip(game.Bob.Zones.Library.CardsView))
            Assert.True(shown == Hidden || shown == card.Name, $"{shown} is {card.Name}");
        foreach (var other in game.Players.Skip(1).Where(seat => seat != game.Carol || name != "Natural Selection"))
            Assert.All(Seen(game, other), shown => Assert.Equal(Hidden, shown));
    }

    [Fact]
    public async Task ACardPutOnTheBottomIsKnownThereUntilTheShuffle()
    {
        using var game = Table();
        game.Place(game.Alice, "Precognition");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueLibraryPick(options => options[0]);
        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();

        Assert.Equal([.. Enumerable.Repeat(Hidden, Deck.Length - 1), "Wastes"], Seen(game, game.Alice));
        foreach (var other in game.Players.Skip(1))
            Assert.All(Seen(game, other), shown => Assert.Equal(Hidden, shown));

        using (game.Game.EnterScope()) LibraryShuffle.ShuffleLibrary(game.Bob, "test");
        Assert.All(Seen(game, game.Alice), shown => Assert.Equal(Hidden, shown));
    }

    [Theory]
    [InlineData("Eye Spy", "U", 0, false)]
    [InlineData("Eye Spy", "U", 0, true)]
    [InlineData("Natural Selection", "G", 0, false)]
    [InlineData("Natural Selection", "G", 0, true)]
    [InlineData("Natural Selection", "G", 1, false)]
    [InlineData("Natural Selection", "G", 1, true)]
    [InlineData("Cruel Fate", "UUUUU", 0, false)]
    [InlineData("Cruel Fate", "UUUUU", 0, true)]
    [InlineData("Cruel Fate", "UUUUU", 1, false)]
    [InlineData("Cruel Fate", "UUUUU", 1, true)]
    public async Task NobodysCardsMoveWhenAPlayerLeavesAtTheQuestion(string name, string mana, int question, bool libraryPlayer)
    {
        using var game = Table();
        var leaver = libraryPlayer ? game.Bob : game.Alice;
        var before = game.Bob.Zones.Library.CardsView.ToArray();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var asked = 0;
        var script = game.Script(game.Alice);
        if (name != "Natural Selection") script.QueueLibraryPick(options => { Leave(); return options[0]; });
        script.QueueChoice(options => { Leave(); return [.. options.Reverse()]; });
        script.QueueYesNo(true);
        if (name == "Natural Selection")
            game.SetAgent(game.Alice, AtAYesNo.Of(script, Leave));

        await ScenarioKit.Cast(game, game.Alice, name, mana, game.Bob);
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.False(leaver.IsInGame);
        Assert.Equal(question + 1, asked);
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Empty(shuffles);
        Assert.Empty(game.Bob.Zones.Graveyard.CardsView);
        if (!libraryPlayer)
        {
            Assert.Equal(before.Length, game.Bob.Zones.Library.Count);
            if (name != "Natural Selection" || question == 0) Assert.Equal(before, game.Bob.Zones.Library.CardsView);
        }
        foreach (var seat in game.Players.Where(seat => seat.IsInGame && seat != game.Alice))
            Assert.All(Seen(game, seat), shown => Assert.Equal(Hidden, shown));

        void Leave()
        {
            if (asked++ != question) return;
            using var scope = game.Game.EnterScope();
            game.Game.Leave(leaver, LeaveReason.Conceded);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task InformationDealerCountsWizardsAsItResolves(int wizards)
    {
        using var game = new TestGame(new TestSeat(Deck: Deck), carol: new(), dave: new());
        var dealer = (Permanent)game.Place(game.Alice, "Information Dealer");
        var other = game.Place(game.Carol, "Prodigal Sorcerer");
        dealer.ClearSummoningSickness();
        var looks = game.Record<CardRevealedEvent>();
        if (wizards == 2) game.Script(game.Alice).QueueChoice(options => [.. options.Reverse()]);

        Assert.True(await game.ActivateAsync(game.Alice, dealer.Abilities.OfType<ActivatedAbility>().Single()));
        if (wizards < 2) game.Leave(dealer, ZoneType.Graveyard);
        if (wizards < 1) game.Leave(other, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(Deck.Take(wizards), looks.Select(look => look.Card.Name));
        Assert.Equal(wizards == 2 ? ["Island", "Wastes"] : Deck.Take(wizards), Seen(game, game.Alice, game.Alice).Where(shown => shown != Hidden));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task DescendantOfSoramaroCountsTheHandAsItResolves(int hand)
    {
        using var game = new TestGame(new TestSeat(Deck: Deck), carol: new(), dave: new());
        var descendant = (Permanent)game.Place(game.Alice, "Descendant of Soramaro");
        var cards = new[] { game.Place(game.Alice, "Plains", ZoneType.Hand), game.Place(game.Alice, "Plains", ZoneType.Hand) };
        var looks = game.Record<CardRevealedEvent>();
        game.AddMana(game.Alice, "UU");

        Assert.True(await game.ActivateAsync(game.Alice, descendant.Abilities.OfType<ActivatedAbility>().Single()));
        using (game.Game.EnterScope())
            foreach (var card in cards.Skip(hand))
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Graveyard, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(Deck.Take(hand), looks.Select(look => look.Card.Name));
        Assert.Equal(Deck, game.Alice.Zones.Library.CardsView.Select(card => card.Name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task DiabolicVisionTakesWhatAShortLibraryHas(int length)
    {
        using var game = new TestGame(new TestSeat(Deck: [.. Deck.Take(length)]), carol: new(), dave: new());
        if (length > 1) game.Script(game.Alice).QueueLibraryPick(options => options[^1]);
        if (length > 2) game.Script(game.Alice).QueueChoice(options => [.. options.Reverse()]);

        await ScenarioKit.Cast(game, game.Alice, "Diabolic Vision", "UB");
        await game.ResolveAsync();

        Assert.Equal(Deck.Take(length).TakeLast(1), game.Alice.Zones.Hand.CardsView.Select(card => card.Name));
        string[] rest = [.. Deck.Take(length).SkipLast(1).Reverse()];
        Assert.Equal(rest, game.Alice.Zones.Library.CardsView.Select(card => card.Name));
        Assert.Equal(rest, Seen(game, game.Alice, game.Alice));
        Assert.False(game.Alice.HasLost);
    }

    [Theory]
    [InlineData("Eye Spy", "U", 0)]
    [InlineData("Wu Spy", "UU", 0)]
    [InlineData("Wu Spy", "UU", 1)]
    [InlineData("Draugr Thought-Thief", "UUU", 0)]
    [InlineData("Cruel Fate", "UUUUU", 1)]
    public async Task AShortLibraryGivesUpWhatItHas(string name, string mana, int length)
    {
        using var game = new TestGame(bob: new TestSeat(Deck: [.. Deck.Take(length)]), carol: new(), dave: new());
        if (name is "Wu Spy" or "Draugr Thought-Thief") game.Script(game.Alice).QueueTargets([game.Bob]);

        if (name is "Wu Spy" or "Draugr Thought-Thief") await ScenarioKit.Cast(game, game.Alice, name, mana);
        else await ScenarioKit.Cast(game, game.Alice, name, mana, game.Bob);
        await game.ResolveAsync();

        // One card that has to go is no question.
        Assert.Equal(Deck.Take(length), game.Bob.Zones.Graveyard.CardsView.Select(card => card.Name));
        Assert.Empty(game.Bob.Zones.Library.CardsView);
        Assert.False(game.Bob.HasLost);
    }

    [Fact]
    public async Task ASavedGameStillKnowsTheOrder()
    {
        static LiveTable Position() => LiveTable.Create(new Seat(Hand: ["Index"], Battlefield: ["Island"],
            Library: Deck), new(), new(), new());
        var table = Position();
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var index = table.In(table.Alice, ZoneType.Hand, "Index");
        GameSnapshot? snapshot = null;
        string[] seen = [], names = [];
        table.Observe = prompt =>
        {
            if (index.Zone != ZoneType.Graveyard || snapshot is not null
                || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            snapshot = facade.SaveSnapshot();
            seen = Known(facade);
            names = [.. facade.Alice.Zones.Library.CardsView.Take(5).Select(card => card.Name)];
        };

        await table.RunAsync(prompt => index.Zone == ZoneType.Hand && facade.CurrentPhase == StepStateType.PreCombatMain
            ? LiveTable.Cast(index) : null, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(names, seen);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot!))!;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(seen, Known(restored));

        static string[] Known(GameFacade facade) => [.. StateSnapshotter.Snapshot(Guid.Empty, 1, null, facade.Alice, facade.Seats,
                facade.LiveStack, facade.Alice).Players.Single(seat => seat.Id == facade.Alice.Id)
            .Library.Cards.Select(card => card.Name).Where(name => name != Hidden)];
    }

    // A scripted yes or no has no callback of its own.
    public class AtAYesNo : DispatchProxy
    {
        private IPlayerAgent _script = null!;
        private Action _asked = null!;

        internal static IPlayerAgent Of(IPlayerAgent script, Action asked)
        {
            var agent = SeatProxies.Over<AtAYesNo>(script);
            ((AtAYesNo)(object)agent)._script = script;
            ((AtAYesNo)(object)agent)._asked = asked;
            return agent;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (args?.OfType<ChoiceRequest>().Any(request => request.Kind == ChoiceKind.YesNo) == true) _asked();
            return method!.Invoke(_script, args);
        }
    }

    private static string[] Seen(TestGame game, Player viewer) => Seen(game, viewer, game.Bob);

    private static string[] Seen(TestGame game, Player viewer, Player owner) =>
        [.. StateSnapshotter.Snapshot(Guid.Empty, 1, null, game.Alice, game.Players, game.Services.Stack, viewer)
            .Players.Single(seat => seat.Id == owner.Id).Library.Cards.Select(card => card.Name)];
}
