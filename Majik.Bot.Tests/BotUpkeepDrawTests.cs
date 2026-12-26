using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class BotUpkeepDrawTests
{
    public static TheoryData<string, string, int, int> Casts()
    {
        var rows = new TheoryData<string, string, int, int>();
        foreach (var card in new[] { "Phyrexian Arena", "Scrawling Crawler" })
            foreach (var strategy in new[] { "heuristic", "mcts" })
                foreach (var seats in new[] { 2, 4 })
                    foreach (var library in new[] { 1, 2, 20 })
                        rows.Add(card, strategy, seats, library);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Casts))]
    public async Task LeavesEnoughForUpkeepAndTheDrawStep(string name, string strategy, int seats, int library)
    {
        using var game = Seated(library, seats);
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        var action = await Choose(game, strategy);
        var casts = LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>();

        if (library == 1)
        {
            action.Should().Be(PriorityAction.Pass);
            casts.Should().BeEmpty();
        }
        else
        {
            // Search may pass on an offered cast. The safety rule must leave the safe cast available.
            var available = casts.Should().ContainSingle().Which;
            await CastAndResolve(game, available, card);
        }

        await game.RunTurnAsync(game.Alice);
        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Library.Count.Should().Be(Math.Max(0, library - 2));
    }

    [Fact]
    public async Task IncludesAnOpponentsGroupDrawBeforeItsOwnUpkeep()
    {
        using var game = Seated(2, 4);
        game.Place(game.Carol, "Scrawling Crawler", ZoneType.Battlefield);
        game.Place(game.Alice, "Phyrexian Arena", ZoneType.Hand);

        (await Choose(game)).Should().Be(PriorityAction.Pass);

        await game.RunTurnAsync(game.Carol);
        await game.RunTurnAsync(game.Alice, turn: 3);
        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Library.Count.Should().Be(0);
    }

    [Fact]
    public async Task CountsTheNewPermanentInItsOwnUpkeepDraw()
    {
        using var game = Seated(2, 2);
        game.Place(game.Alice, "Swamp", ZoneType.Battlefield);
        game.Place(game.Alice, "Walking Corpse", ZoneType.Battlefield);
        var muse = game.Place(game.Alice, "Graveborn Muse", ZoneType.Hand);

        (await Choose(game)).Should().Be(PriorityAction.Pass);

        (await game.CastAsync(game.Alice, muse)).Should().BeTrue();
        await game.ResolveAsync();
        await game.RunTurnAsync(game.Alice);
        game.Alice.HasLost.Should().BeTrue();
    }

    [Fact]
    public async Task TakesTheGroupDrawWhenItWinsBeforeTheNormalDraw()
    {
        using var game = Seated(1, 4, opposingLibrary: 1);
        var card = game.Place(game.Alice, "Scrawling Crawler", ZoneType.Hand);

        await CastAndResolve(game, await Choose(game), card);

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 5);
        result.Winner.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task CastsWithAWorkingEmptyLibraryReplacement()
    {
        using var game = Seated(1, 2);
        game.Place(game.Alice, "Laboratory Maniac", ZoneType.Battlefield);
        var card = game.Place(game.Alice, "Phyrexian Arena", ZoneType.Hand);

        await CastAndResolve(game, await Choose(game), card);

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 3);
        result.Winner.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task KeepsASafeCastWhenTheNormalDrawIsSkipped()
    {
        using var game = Seated(1, 2);
        game.Place(game.Alice, "Necropotence", ZoneType.Battlefield);
        var card = game.Place(game.Alice, "Phyrexian Arena", ZoneType.Hand);

        await CastAndResolve(game, await Choose(game), card);
        await game.RunTurnAsync(game.Alice);

        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Library.Count.Should().Be(0);
    }

    [Fact]
    public async Task AnOptionalUpkeepDrawDoesNotCommitACard()
    {
        using var game = Seated(2, 2);
        var card = game.Place(game.Alice, "Eye of Vecna", ZoneType.Hand);

        await CastAndResolve(game, await Choose(game), card);
        game.Script(game.Alice).QueueYesNo(false);
        await game.RunTurnAsync(game.Alice);

        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Library.Count.Should().Be(0);
    }

    [Theory]
    [InlineData("Scrawling Crawler", null, 2, 1, true)]
    [InlineData("Scrawling Crawler", null, 2, 2, true)]
    [InlineData("Scrawling Crawler", null, 2, 3, false)]
    [InlineData("Scrawling Crawler", null, 4, 2, true)]
    [InlineData("Scrawling Crawler", null, 4, 3, false)]
    [InlineData("Phyrexian Arena", "Underworld Dreams", 2, 1, true)]
    [InlineData("Phyrexian Arena", "Underworld Dreams", 2, 2, false)]
    public async Task CountsWhatDrawingCostsAnOpponentBeforeTheNormalDraw(
        string name, string? standing, int seats, int life, bool wins)
    {
        // CR 503.1, 504.1, 704.5a: the opponent draws in its own draw step, and in our upkeep if the draw is a group's.
        using var game = Seated(1, seats, opposingLife: life);
        if (standing is not null) game.Place(game.Alice, standing);
        var card = game.Place(game.Alice, name, ZoneType.Hand);

        var action = await Choose(game);
        if (!wins)
        {
            action.Should().Be(PriorityAction.Pass);
            return;
        }

        await CastAndResolve(game, action, card);
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: seats + 1);
        result.Winner.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CountsWhatDrawingCostsTheBot(int life, bool offered)
    {
        // CR 704.5a: the normal draw leaves it alive at 2, the draw before it does not.
        using var game = Seated(10, 2, life: life);
        game.Place(game.Bob, "Underworld Dreams");
        game.Place(game.Alice, "Staff of Nin", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp");

        Offered(game).Should().HaveCount(offered ? 1 : 0);
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(2, 1, false)]
    [InlineData(3, 1, true)]
    public void HoldsADrawOnlyWhenItIsWhatCostsTheGame(int library, int arenas, bool offered)
    {
        // Two Arenas and the normal draw already need three cards: with two the bot is lost unless it finds an answer.
        using var game = Seated(library, 2);
        for (var i = 0; i < arenas; i++) game.Place(game.Alice, "Phyrexian Arena");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Reach Through Mists", ZoneType.Hand);

        Offered(game).Should().HaveCount(offered ? 1 : 0);
    }

    [Fact]
    public void OffersThePermanentWhenTheNextDrawIsAlreadyLost()
    {
        using var game = Seated(1, 2);
        game.Place(game.Alice, "Phyrexian Arena");
        game.Place(game.Alice, "Scrawling Crawler", ZoneType.Hand);

        Offered(game).Should().ContainSingle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsTheConditionOfTheDraw(bool holds)
    {
        using var game = Seated(1, 2);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, holds ? "Baloth Woodcrasher" : "Walking Corpse");
        game.Place(game.Alice, "Colossal Majesty", ZoneType.Hand);

        // CR 603.4: with no creature of power 4 it does not trigger.
        Offered(game).Should().HaveCount(holds ? 0 : 1);
    }

    [Theory]
    [InlineData("face down", 1)]
    [InlineData("stolen from us", 1)]
    [InlineData("stolen by us", 0)]
    public void CountsAStandingDrawForItsPresentControllerAndFace(string state, int offered)
    {
        // Two cards: enough for the new Arena and the normal draw, not for a second Arena as well.
        using var game = Seated(2, 2);
        var owner = state == "stolen by us" ? game.Bob : game.Alice;
        var standing = (Permanent)game.Place(owner, "Phyrexian Arena");
        if (state == "face down") standing.MarkFaceDown();
        else standing.ChangeController(owner == game.Bob ? game.Alice : game.Bob);
        game.Place(game.Alice, "Phyrexian Arena", ZoneType.Hand);

        Offered(game).Should().HaveCount(offered);
    }

    private static IEnumerable<PriorityAction.CastSpell> Offered(TestGame game) =>
        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.CastSpell>();

    private static TestGame Seated(int library, int seats, int opposingLibrary = 20, int? opposingLife = null, int? life = null)
    {
        var self = new TestSeat(life, Deck: [.. Enumerable.Repeat("Swamp", library)]);
        var opponent = new TestSeat(opposingLife, Deck: [.. Enumerable.Repeat("Swamp", opposingLibrary)]);
        var game = new TestGame(alice: self, bob: opponent, carol: seats == 4 ? opponent : null,
            dave: seats == 4 ? opponent : null);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 3; i++)
            game.Place(game.Alice, "Swamp", ZoneType.Battlefield);
        return game;
    }

    private static BotPlayerAgent Bot(Player player, string strategy) =>
        new(player, new BotConfig("Default", RandomSeed: 1, Strategy: strategy, MaxMctsIterations: 8));

    private static Task<PriorityAction> Choose(TestGame game, string strategy = "heuristic") =>
        Bot(game.Alice, strategy).ChoosePriorityActionAsync(game.Context(game.Alice));

    private static async Task CastAndResolve(TestGame game, PriorityAction action, ICard card)
    {
        action.Should().BeOfType<PriorityAction.CastSpell>().Which.Card.Should().BeSameAs(card);
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.CardsView.Should().Contain(c => c.Name == card.Name);
    }
}
