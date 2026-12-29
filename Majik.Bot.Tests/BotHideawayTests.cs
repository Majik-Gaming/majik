using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 702.75a, 406.3, 701.20a — the bot at a hideaway land: it answers the look with a card it may see, the same
/// card every time, and what it is not allowed to look at is nothing it computes from (#6030 holds for the
/// face-down card a hideaway of the opponent hides).
/// </summary>
public sealed class BotHideawayTests
{
    private static string Describe(PriorityAction action) => action switch
    {
        PriorityAction.CastSpell cast => $"cast {cast.Card.Name}",
        PriorityAction.PlayLand play => $"play {((ICard)play.Land).Name}",
        _ => action.GetType().Name,
    };

    private static async Task<(string Exiled, string[] Order)> HidesAway(int seed, Func<Player, IPlayerAgent> bot)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Siege Rhino", "Grizzly Bears", "Island", "Mountain"]), seed: seed);
        game.SetAgent(game.Alice, bot(game.Alice));

        game.Enter(game.Alice, "Mosswort Bridge");
        await game.ResolveAsync();

        var exiled = (Card)game.Alice.Zones.Exile.GetCards().Single();
        exiled.IsExiledFaceDown.Should().BeTrue();
        exiled.MayLookAtFaceDownExile(game.Alice).Should().BeTrue();
        exiled.MayLookAtFaceDownExile(game.Bob).Should().BeFalse();
        game.Alice.Zones.Library.Count.Should().Be(4);
        return (exiled.Name, game.Alice.Zones.Library.GetCards().Select(c => c.Name).ToArray());
    }

    private static IPlayerAgent TableBot(Player player) =>
        BotSeat.Create(player, BotSeat.ConfigFor("Default", seed: 1, "heuristic"));

    [Fact]
    public async Task TheTableBotAnswersTheLookWithoutAPromptLeftOpenAndTheSameWayEachTime()
    {
        var first = await HidesAway(seed: 1, TableBot);
        first.Exiled.Should().Be("Forest", "the bot's answer to a pick among revealed cards is the first offered");
        var again = await HidesAway(seed: 1, TableBot);
        again.Exiled.Should().Be(first.Exiled);
        again.Order.Should().Equal(first.Order, "the same seed gives the same game");
        (await HidesAway(seed: 5, TableBot)).Exiled.Should().Be(first.Exiled, "the choice does not depend on the seed");
    }

    [Fact]
    public async Task TheEnginesHeuristicBotExilesTheCardOfMostManaValue() =>
        (await HidesAway(seed: 1, _ => new HeuristicBotAgent())).Exiled.Should().Be("Siege Rhino");

    [Fact]
    public async Task TheDeterministicBotExilesTheFirstCard() =>
        (await HidesAway(seed: 1, _ => new DeterministicBotAgent())).Exiled.Should().Be("Forest");

    // Two games that differ only in the card the opponent hid: the bot, at 1 life, scores the same and chooses the same.
    private static async Task<(double Score, string Choice, double Reach)> WithOpponentsHiddenCard(string hidden)
    {
        using var game = new TestGame(alice: new(Life: 1), bob: new(Deck: [hidden, "Forest", "Island", "Swamp", "Mountain"]));
        var drake = (Permanent)game.Place(game.Bob, "Crackling Drake");
        game.Script(game.Bob).QueueFromRevealed((revealed, _) => revealed.First(card => card.Name == hidden));
        game.Enter(game.Bob, "Mosswort Bridge");
        await game.ResolveAsync();
        ((Card)game.Bob.Zones.Exile.GetCards().Single()).IsExiledFaceDown.Should().BeTrue();
        drake.GetEffectivePower().Should().Be(0, "the other bot's public power cannot disclose the hidden card");
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var ctx = game.Context(game.Alice);
        var weights = ArchetypeWeights.Default with { HiddenReach = 1.0 };

        return (BoardEval.Score(ctx, game.Alice, weights),
            Describe(new PriorityPolicy(weights).Pick(ctx, game.Alice)),
            BoardEval.HiddenReachPenalty(game.Alice, game.Bob));
    }

    [Fact]
    public async Task AnOpponentsHiddenCardIsNothingTheBotComputesFrom()
    {
        var bolt = await WithOpponentsHiddenCard("Lightning Bolt");
        var forest = await WithOpponentsHiddenCard("Forest");

        bolt.Reach.Should().Be(0, "a bolt that was hidden away is not counted as reach");
        bolt.Should().Be(forest);
    }
}
