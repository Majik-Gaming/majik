using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RevealUntilInAGameTests
{
    [Theory]
    [ProvesFamily("line." + InstructionSpellFamily.FamilyName, Scenario.Replacement, Partition = RevealToMatchSpellGame.RowId)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HarvestOffersTheKindThenHonorsAReplacementOfTheFoundCard(int seats)
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest", "Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
        var player = game.Alice;
        var library = player.Zones.Library.CardsView.ToArray();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == library[1] && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        var drawn = game.Record<CardDrawnEvent>();
        game.Place(player, "Psychosis Crawler");
        game.Script(player).QueueMode(0);
        await ScenarioKit.Cast(game, player, "Abundant Harvest", "G");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, library[1].Zone);
        Assert.Equal<ICard>([library[2], library[0]], player.Zones.Library.CardsView);
        Assert.Empty(drawn);
    }

    [Theory]
    [InlineData(2, 0, -1)]
    [InlineData(4, 0, -1)]
    [InlineData(2, 3, 0)]
    [InlineData(4, 3, 1)]
    [InlineData(2, 3, -1)]
    [InlineData(4, 3, -1)]
    [InlineData(2, 100, 99)]
    [InlineData(4, 100, 99)]
    public async Task HarvestRevealsExactlyThroughTheFirstNonland(int seats, int size, int index)
    {
        var names = Enumerable.Repeat("Island", size).ToArray();
        if (index >= 0) names[index] = "Grizzly Bears";
        using var game = new TestGame(new(Deck: names),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var library = you.Zones.Library.CardsView.ToArray();
        var revealedCount = index < 0 ? size : index + 1;
        var revealed = new List<ICard>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            Assert.Null(e.Viewers);
            Assert.Same(you, e.Player);
            Assert.Equal(ZoneType.Library, e.Card.Zone);
            Assert.All(game.Players, viewer =>
            {
                Assert.True(HiddenZoneReveals.GrantsSight(e.Card, viewer));
                Assert.All(library[revealedCount..], hidden => Assert.False(HiddenZoneReveals.GrantsSight(hidden, viewer)));
            });
            revealed.Add(e.Card);
        });
        var decisionLog = new DecisionLog();
        decisionLog.Attach(game.Game);
        game.Script(you).QueueMode(1);
        const int seed = 37;
        GameRandomRegistry.Set(you, new GameRandom(seed));
        var expectedBottom = library.Take(index < 0 ? size : index).ToList();
        new GameRandom(seed).Shuffle(expectedBottom);

        await ScenarioKit.Cast(game, you, "Abundant Harvest", "G");
        Assert.Empty(revealed);
        await game.ResolveAsync();

        Assert.Equal(library[..revealedCount], revealed);
        Assert.Equal(library[revealedCount..].Concat(expectedBottom), you.Zones.Library.CardsView);
        Assert.Equal(index < 0 ? [] : new[] { library[index] }, you.Zones.Hand.CardsView);
        var kinds = Assert.Single(decisionLog.Entries.Select(entry => entry.Decision).OfType<ChooseOption>());
        Assert.Equal(["Land", "Nonland"], kinds.Options);
        Assert.All(library, card => Assert.False(HiddenZoneReveals.GrantsSight(card, game.Bob)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCommanderZoneReplacementDoesNotTakeAnotherMatch(int seats)
    {
        var other = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(new(Deck: ["Island", "Forest"], Commanders: ["Kenrith, the Returned King"]), other,
            carol: seats == 4 ? other : null, dave: seats == 4 ? other : null, format: GameFormat.Commander);
        var you = game.Alice;
        var commander = game.CommandersOf(you).Single();
        game.Script(you).QueueYesNo(false);
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Library);
        game.Place(you, "Grizzly Bears", ZoneType.Library);
        var library = you.Zones.Library.CardsView.ToArray();
        Assert.Same(commander, library[2]);
        var reveals = game.Record<CardRevealedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(you).QueueMode(1);
        game.Script(you).QueueYesNo(true);

        await ScenarioKit.Cast(game, you, "Abundant Harvest", "G");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Empty(drawn);
        Assert.Equal(library[..3], reveals.Select(e => e.Card));
        Assert.Same(library[3], you.Zones.Library.CardsView[0]);
        Assert.Equal(library[..2].Select(card => card.InstanceId).Order(),
            you.Zones.Library.CardsView.Skip(1).Select(card => card.InstanceId).Order());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task HuntTakesTheEntirePrefixEvenWhenNoNonlandAppears(int seats, bool allLands)
    {
        using var game = new TestGame(new(Deck: allLands ? ["Island", "Mountain", "Forest"] : ["Island", "Hill Giant", "Forest"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var library = you.Zones.Library.CardsView.ToArray();
        var prefix = allLands ? library : library[..2];
        var reveals = game.Record<CardRevealedEvent>();
        var moves = game.Record<CardMovedEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        await ScenarioKit.Cast(game, you, "Treasure Hunt", "1U");
        await game.ResolveAsync();

        Assert.Equal(prefix, reveals.Select(e => e.Card));
        Assert.Equal(prefix, you.Zones.Hand.CardsView);
        Assert.Equal(library.Skip(prefix.Length), you.Zones.Library.CardsView);
        var taken = moves.Where(move => move.FromZone == ZoneType.Library).ToArray();
        Assert.Equal(prefix, taken.Select(move => move.Card));
        Assert.NotNull(Assert.Single(taken.Select(move => move.Simultaneous).Distinct()));
        Assert.Empty(drawn);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsChooseTheKindFromTheHandAndBattlefield(bool client, bool enoughLands)
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest", "Grizzly Bears"]), carol: new(), dave: new());
        var you = game.Alice;
        var library = you.Zones.Library.CardsView.ToArray();
        if (enoughLands)
            for (var i = 0; i < 4; i++) game.Place(you, "Forest");
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: 31))
            : new HeuristicBotAgent();
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, you, "Abundant Harvest", "G");
        game.SetAgent(you, bot);
        Assert.All(library, card => Assert.False(HiddenZoneReveals.GrantsSight(card, you)));

        await game.ResolveAsync();

        Assert.Same(library[enoughLands ? 0 : 1],
            Assert.Single(moves, move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand).Card);
        Assert.Equal<ICard>(enoughLands ? [library[1], library[2]] : [library[2], library[0]], you.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOperationCanLeaveTheHitForItsCallerOrSendTheRemainderToGraveyard(bool graveyard)
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Grizzly Bears", "Forest", "Island"]));
        var player = game.Alice;
        var cards = player.Zones.Library.CardsView.ToArray();
        var hit = ((Card)cards[2]).Ref;
        var visited = new List<ICard>();
        var ctx = new Majik.Core.Abilities.ResolutionContext(player, null, game.Context(player), []);
        if (!graveyard) game.Script(player).QueueChoice(options => options.Reverse().ToArray());

        var result = await LibraryRevealUntil.ResolveAsync(player, ctx, "reveal to land", card =>
        {
            visited.Add(card);
            return card == cards[2];
        }, graveyard ? RevealHitDestination.Battlefield : RevealHitDestination.Keep,
            graveyard ? RevealRemainderDestination.Graveyard : RevealRemainderDestination.ChosenBottom);

        Assert.Equal(cards[..3], visited);
        Assert.Same(cards[2], result.Found);
        Assert.Equal(hit, result.Original);
        if (graveyard)
        {
            Assert.Equal(ZoneType.Library, result.Move!.Value.From);
            Assert.Equal(ZoneType.Battlefield, result.Move.Value.To);
            Assert.Equal(((Card)cards[2]).Ref, result.Move.Value.Result);
            Assert.Equal(cards[..2], player.Zones.Graveyard.CardsView);
            Assert.Equal<ICard>([cards[3]], player.Zones.Library.CardsView);
        }
        else
        {
            Assert.Null(result.Move);
            Assert.Equal<ICard>([cards[2], cards[3], cards[1], cards[0]], player.Zones.Library.CardsView);
        }
    }

    [Fact]
    public async Task AHitThatLeftAndReturnedCannotBeTakenUsingItsOldReveal()
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest", "Island"]));
        var you = game.Alice;
        var library = you.Zones.Library.CardsView.ToArray();
        var original = ((Card)library[1]).Ref;
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            if (e.Card != library[1]) return;
            game.Services.Zones.MoveCard(e.Card, ZoneType.Library, ZoneType.Exile);
            game.Services.Zones.MoveCard(e.Card, ZoneType.Exile, ZoneType.Library);
        });
        game.Script(you).QueueMode(0);

        await ScenarioKit.Cast(game, you, "Abundant Harvest", "G");
        await game.ResolveAsync();

        Assert.NotEqual(original, ((Card)library[1]).Ref);
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Equal<ICard>([library[2], library[1], library[0]], you.Zones.Library.CardsView);
    }
}
