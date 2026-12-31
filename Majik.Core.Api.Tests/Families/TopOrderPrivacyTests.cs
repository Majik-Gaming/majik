using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TopOrderPrivacyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheControllerOrdersOnlyTheNamedLibrary(bool targeted)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var owner = targeted ? game.Bob : game.Alice;
        ICard[] before = [.. new[] { "Forest", "Island", "Mountain", "Plains" }
            .Select(name => game.Place(owner, name, ZoneType.Library))];
        var words = "look at the top three cards of "
            + (targeted ? "target player's" : "your") + " library, then put them back in any order";
        var frame = TriggerProductGame.Frame("When this creature enters", words);
        var definition = Majik.Core.Definitions.CardDefinition.Creature("Fixture Looker", "", 2, 4)
            .WithAbility(frame).Build();
        var source = game.Place(game.Alice, (Card)Majik.Core.Definitions.DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        if (targeted) game.Script(game.Alice).QueueTargets([owner]);
        game.Script(game.Alice).QueueChoice(options =>
        {
            Assert.Equal(before.Take(3), options.Cast<ICard>());
            foreach (var seat in game.Players)
            foreach (var card in before.Take(3))
                Assert.Equal(seat == game.Alice, HiddenZoneReveals.GrantsSight(card, seat));
            return [before[2], before[0], before[1]];
        });

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(new[] { before[2], before[0], before[1], before[3] }, owner.Zones.Library.CardsView);
        Assert.Equal(before.Take(3), reveals.Select(reveal => reveal.Card));
        foreach (var reveal in reveals)
        {
            Assert.Equal(new[] { game.Alice }, reveal.Viewers);
            Assert.Equal(reveal.Card.Name, EventPayloadBuilder.Build(reveal, game.Alice, null).GetProperty("cardName").GetString());
            foreach (var seat in game.Players.Where(seat => seat != game.Alice))
            {
                var masked = EventPayloadBuilder.Build(reveal, seat, null);
                Assert.True(masked.GetProperty("hidden").GetBoolean());
                Assert.Equal("(hidden)", masked.GetProperty("cardName").GetString());
            }
        }
        string[] Snapshot(Majik.Core.Players.Player? viewer) =>
            StateSnapshotter.Snapshot(Guid.Empty, 1, null, game.Alice, game.Players, game.Services.Stack, viewer)
                .Players.Single(seat => seat.Id == owner.Id).Library.Cards.Select(card => card.Name).ToArray();

        Assert.Equal(new[] { "Mountain", "Forest", "Island", "(hidden)" }, Snapshot(game.Alice));
        foreach (var seat in game.Players.Where(seat => seat != game.Alice))
            Assert.All(Snapshot(seat), name => Assert.Equal("(hidden)", name));
        Assert.All(Snapshot(null), name => Assert.Equal("(hidden)", name));

        var fork = SandboxGame.From(game.Players, new GameRandom(41),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        var copiedOwner = fork.State.PlayerFor(owner);
        var copiedViewer = fork.State.PlayerFor(game.Alice);
        using (fork.Driver.Open())
        {
            Assert.All(copiedOwner.Zones.Library.CardsView.Take(3),
                card => Assert.True(HiddenZoneReveals.KnowsLibraryOrder(card, copiedViewer)));
            Assert.All(copiedOwner.Zones.Library.CardsView, card =>
                Assert.False(HiddenZoneReveals.KnowsLibraryOrder(card, fork.State.PlayerFor(game.Carol))));
            LibraryShuffle.ShuffleLibrary(copiedOwner, "test");
            Assert.All(copiedOwner.Zones.Library.CardsView,
                card => Assert.False(HiddenZoneReveals.KnowsLibraryOrder(card, copiedViewer)));
        }
        Assert.Equal(new[] { "Mountain", "Forest", "Island", "(hidden)" }, Snapshot(game.Alice));

        var decision = new ChooseOrder<ICard>(game.Alice, new DecisionContext(DecisionReason.ReorderLibrary, "Order"), before[..3]);
        Assert.False(decision.Check([before[0], before[0], before[2]]).IsLegal);
        Assert.False(decision.Check([before[0], before[2]]).IsLegal);

        using (game.Game.EnterScope())
            await Fx.DrawCardsAsync(owner, 1, ResolutionContext.For(owner, null, game.Context(owner), null));
        Assert.Contains(before[2], owner.Zones.Hand.CardsView);
        using (game.Game.EnterScope()) LibraryShuffle.ShuffleLibrary(owner, "test");
        Assert.All(Snapshot(game.Alice), name => Assert.Equal("(hidden)", name));
    }

    [Theory]
    [InlineData("Visions", "W", 2, 2)]
    [InlineData("Visions", "W", 2, 4)]
    [InlineData("Natural Selection", "G", 3, 2)]
    [InlineData("Natural Selection", "G", 3, 4)]
    public async Task OnlyTheTargetShufflesAndOnlyTheOrderSpellAsksForAnOrder(string name, string mana, int count, int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var target = game.Bob;
        ICard[] cards = [.. new[] { "Forest", "Island", "Mountain" }.Take(count)
            .Select(card => game.Place(target, card, ZoneType.Library))];
        game.Place(game.Alice, "Wastes", ZoneType.Library);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var searches = game.Record<ZonesSearchedEvent>();
        var surveils = game.Record<SurveilEvent>();
        game.Script(game.Alice).QueueChoice(options => options.Reverse().ToArray());
        game.Script(game.Alice).QueueYesNo(true);

        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await game.ResolveAsync();

        Assert.Equal(count == 2 ? 0 : 1, log.Entries.Count(entry => entry.Decision is ChooseOrder<ICard>));
        Assert.Same(target, Assert.Single(shuffles).Player);
        Assert.Empty(searches);
        Assert.Empty(surveils);
        Assert.Equal(cards.Select(card => card.Name).Order(), target.Zones.Library.CardsView.Select(card => card.Name).Order());
        Assert.All(target.Zones.Library.CardsView, card => Assert.False(HiddenZoneReveals.KnowsLibraryOrder(card, game.Alice)));
    }

    [Fact]
    public async Task ADeclinedEyeSpyStillLetsOnlyTheCasterKnowTheTopCard()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var top = game.Place(game.Bob, "Forest", ZoneType.Library);
        game.Place(game.Bob, "Island", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            Assert.Same(top, Assert.Single(options));
            return null;
        });

        await ScenarioKit.Cast(game, game.Alice, "Eye Spy", "U", game.Bob);
        await game.ResolveAsync();

        Assert.Same(top, game.Bob.Zones.Library.CardsView[0]);
        Assert.Equal(new[] { "Forest", "(hidden)" }, LibrarySnapshot(game, game.Bob, game.Alice));
        Assert.All(LibrarySnapshot(game, game.Bob, game.Bob), name => Assert.Equal("(hidden)", name));
        Assert.All(LibrarySnapshot(game, game.Bob, game.Carol), name => Assert.Equal("(hidden)", name));
    }

    [Fact]
    public async Task ASecondPrivateOrderOnlyForgetsTheCardsItReorders()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Island", "Mountain", "Plains", "Swamp", "Wastes"]),
            carol: new(), dave: new());
        var owner = game.Alice;
        game.Script(owner).QueueChoice(options => options.Reverse().ToArray());
        await ScenarioKit.Cast(game, owner, "Index", "U");
        await game.ResolveAsync();
        Assert.Equal(new[] { "Swamp", "Plains", "Mountain", "Island", "Forest", "(hidden)" }, LibrarySnapshot(game, owner, owner));

        game.Script(game.Carol).QueueChoice(options => options.Reverse().ToArray());
        game.Script(game.Carol).QueueYesNo(false);
        await ScenarioKit.Cast(game, game.Carol, "Natural Selection", "G", owner);
        await game.ResolveAsync();

        Assert.Equal(new[] { "(hidden)", "(hidden)", "(hidden)", "Island", "Forest", "(hidden)" }, LibrarySnapshot(game, owner, owner));
        Assert.Equal(new[] { "Mountain", "Plains", "Swamp", "(hidden)", "(hidden)", "(hidden)" }, LibrarySnapshot(game, owner, game.Carol));
        Assert.All(LibrarySnapshot(game, owner, game.Bob), name => Assert.Equal("(hidden)", name));
    }

    private static string[] LibrarySnapshot(TestGame game, Majik.Core.Players.Player owner, Majik.Core.Players.Player viewer) =>
        StateSnapshotter.Snapshot(Guid.Empty, 1, null, game.Alice, game.Players, game.Services.Stack, viewer)
            .Players.Single(seat => seat.Id == owner.Id).Library.Cards.Select(card => card.Name).ToArray();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsFavorTheNeededDrawOnlyForTheirOwnLibrary(bool targeted, bool shipped)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Shock", "Mountain", "Grizzly Bears", "Island"]),
            new TestSeat(Deck: ["Forest", "Shock", "Grizzly Bears", "Island"]),
            carol: new(Deck: ["Mountain", "Island"]), dave: new(Deck: ["Swamp", "Forest"]),
            seed: 41, playersGame: true);
        var you = game.Alice;
        var owner = targeted ? game.Bob : you;
        if (targeted) await ScenarioKit.Cast(game, you, "Natural Selection", "G", owner);
        else await ScenarioKit.Cast(game, you, "Sage of Epityr", "U");
        foreach (var player in game.Players)
            game.SetAgent(player, shipped ? BotSeat.Create(player, "Default", 41, "heuristic") : new HeuristicBotAgent());
        var shuffles = game.Record<LibraryShuffledEvent>();

        await game.ResolveAsync();

        Assert.Equal(targeted ? "Shock" : "Mountain", owner.Zones.Library.CardsView[0].Name);
        Assert.Empty(shuffles);
        var result = await game.PlayOnAsync(you, turn: 2, lastTurn: 30).WaitAsync(HangGuard.Bound);
        Assert.True(result.TurnsPlayed > 4);
        Assert.Single(game.Players, player => player.IsInGame);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Case the Joint", 1)]
    public Task EveryLookFollowsBothDraws(int seats) => TopOrderJoinedSpells.Play("Case the Joint",
        "Draw two cards, then look at the top card of each player's library", seats);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Discombobulate", 1)]
    public Task OrderingFollowsTheCounter(int seats) => TopOrderJoinedSpells.Play("Discombobulate",
        "Counter target spell. Look at the top four cards of your library, then put them back in any order", seats);

    [Fact]
    public Task AnIllegalTargetPreventsTheLaterLook() => TopOrderJoinedSpells.Play("Discombobulate",
        "Counter target spell. Look at the top four cards of your library, then put them back in any order", 4, loseTarget: true);
}
