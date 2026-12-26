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

    private static TestGame Seated(int library, int seats, int opposingLibrary = 20)
    {
        var self = new TestSeat(Deck: [.. Enumerable.Repeat("Swamp", library)]);
        var opponent = new TestSeat(Deck: [.. Enumerable.Repeat("Swamp", opposingLibrary)]);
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
