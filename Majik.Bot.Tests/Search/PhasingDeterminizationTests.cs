using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class PhasingDeterminizationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVisiblePhasedCardIsNotDealtIntoTheOpponentsHand(bool faceDown)
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (faceDown) bear.MarkFaceDown();
        bear.ChangeController(game.Alice);
        game.Place(game.Bob, "Forest", ZoneType.Hand);
        PhaseGroups.Apply(phaseOut: [bear], phaseIn: []);
        if (faceDown) Assert.Empty(SeatLibrary.VisibleDeckNames(game.Bob, game.Bob));

        DeterminizationSampler.Resample(game.Players, game.Alice.Id, ["Grizzly Bears", "Forest"], worldSeed: 1234);

        Assert.Equal("Forest", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
        Assert.Empty(game.Bob.Zones.Library.CardsView);
        Assert.Same(bear, game.Game.TryGetRetained(bear.Ref));
    }

    [Fact]
    public void ATokenCopyOfADeckCardIsNoCardOfTheDeck()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var token = TokenFactory.CreateCopies(bear, game.Bob).Single();
        game.Place(game.Bob, "Forest", ZoneType.Hand);

        // CR 111.1: nothing of the list has been seen, whether the token is there or away.
        Assert.Empty(SeatLibrary.VisibleDeckNames(game.Alice, game.Bob));
        PhaseGroups.Apply(phaseOut: [token], phaseIn: []);
        Assert.Empty(SeatLibrary.VisibleDeckNames(game.Alice, game.Bob));
        DeterminizationSampler.Resample(game.Players, game.Alice.Id, ["Grizzly Bears"], worldSeed: 1234);

        Assert.Equal("Grizzly Bears", Assert.Single(game.Bob.Zones.Hand.CardsView).Name);
    }

    [Fact]
    public void TheOnlyLandInTheDealtDeckIsKnownToBeAway()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Opt"]));
        var forest = Assert.IsAssignableFrom<Permanent>(game.Alice.Zones.Library.CardsView.Single(c => c.Name == "Forest"));
        game.Services.Zones.MoveCard(forest, ZoneType.Library, ZoneType.Battlefield);
        PhaseGroups.Apply([forest], []);

        Assert.False(SeatLibrary.MayHoldLand(game.Alice, []));
        Assert.Equal(1, SeatLibrary.SurelyNonland(game.Alice));
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task APhasedPermanentOffersNeitherBotAnAction(string strategy)
    {
        using var game = new TestGame(alice: new(Deck: ["Kalonian Tusker"]));
        using var scope = game.Game.EnterScope();
        var card = ManifestEffect.Resolve(game.Alice, game.Services.Zones)!;
        game.AddMana(game.Alice, "GG");
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 11,
            Strategy: strategy, MaxMctsIterations: 1));
        game.SetTurn(game.Alice);
        var context = game.Context(game.Alice);
        Assert.Contains(LegalActionEnumerator.ForPriority(context, game.Alice), a => a is PriorityAction.TurnFaceUp);
        PhaseGroups.Apply([card], []);

        Assert.DoesNotContain(LegalActionEnumerator.ForPriority(context, game.Alice), a => a is PriorityAction.TurnFaceUp);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(context));
    }
}
