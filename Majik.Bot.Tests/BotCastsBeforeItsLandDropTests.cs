using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 603.4: a creature whose entry asks for an opponent with more lands is cast before the land drop that
/// would even them, for both bots in real games.</summary>
public sealed class BotCastsBeforeItsLandDropTests
{
    public static TheoryData<bool, int, string> Bots()
    {
        var data = new TheoryData<bool, int, string>();
        foreach (var clientBot in new[] { true, false })
        foreach (var seats in new[] { 2, 4 })
        {
            data.Add(clientBot, seats, "Knight of the White Orchid");
            data.Add(clientBot, seats, "Loyal Warhound");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task TheSearchIsNotLostToItsOwnLandDrop(bool clientBot, int seats, string card)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Plains", 10)]);
        using var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats > 2 ? Seat() : null,
            dave: seats > 3 ? Seat() : null);
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent());
        foreach (var opponent in game.Players.Skip(1))
            for (var i = 0; i < 3; i++) game.Place(opponent, "Plains");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains", ZoneType.Hand);
        var held = game.Place(game.Alice, card, ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Battlefield, held.Zone);
        // The two there, the one it found and the one played after.
        Assert.Equal(4, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.HasType(CardType.Land)));
    }

    /// <summary>A dearer creature the bot can pay for as well does not send the land out first.</summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task ADearerCreatureDoesNotLetTheLandGoFirst(bool clientBot, int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Plains", 10)]);
        using var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats > 2 ? Seat() : null,
            dave: seats > 3 ? Seat() : null);
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent());
        foreach (var opponent in game.Players.Skip(1))
            for (var i = 0; i < 6; i++) game.Place(opponent, "Plains");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains", ZoneType.Hand);
        var knight = game.Place(game.Alice, "Knight of the White Orchid", ZoneType.Hand);
        var dearest = game.Place(game.Alice, "Ballynock Cohort", ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Battlefield, knight.Zone);
        Assert.Equal(ZoneType.Battlefield, dearest.Zone);
        Assert.Equal(7, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.HasType(CardType.Land)));
    }
}
