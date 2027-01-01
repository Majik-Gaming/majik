using Majik.Bot;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CoinFlipBotsInAGameTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsUseTheSweepFromBehindAndKeepTheirOwnBetterBoard(bool client, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        await Sweep(client, behind: true, seed: 705);
        await Sweep(client, behind: false, seed: 705);
        if (seats == 4) await Sweep(client, behind: true, seed: 706);
    }

    private static async Task Sweep(bool client, bool behind, int seed)
    {
        using var game = new TestGame(seed: seed);
        game.Place(game.Alice, "Boompile");
        var (ahead, trailing) = behind ? (game.Bob, game.Alice) : (game.Alice, game.Bob);
        game.Place(trailing, "Grizzly Bears");
        for (var i = 0; i < 3; i++) game.Place(ahead, "Colossal Dreadmaw");
        var flips = game.Record<CoinFlippedEvent>();
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();

        Assert.Equal(behind ? 1 : 0, flips.Count);
        if (behind) Assert.Same(game.Alice, flips[0].Flipper);
    }

    [Theory, InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task AThreeLifeBotDoesNotPayItsLastLifeForTheFlip(bool client, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new(Life: 3), seed: 705);
        var swindler = (Majik.Core.Cards.Permanent)game.Place(game.Alice, "Tavern Swindler");
        swindler.ClearSummoningSickness();
        game.Place(game.Bob, "Grizzly Bears");
        var flips = game.Record<CoinFlippedEvent>();
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();

        Assert.Equal(3, game.Alice.LifeTotal);
        Assert.False(swindler.IsTapped);
        Assert.Empty(flips);
    }

    [Theory, InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task BothBotsCastTheSpellThatCanGiveAnExtraTurn(bool client, int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 705);
        var spell = game.Place(game.Alice, "Stitch in Time", ZoneType.Hand);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Colossal Dreadmaw");
        var flips = game.Record<CoinFlippedEvent>();
        game.AddMana(game.Alice, "CUR");
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Same(game.Alice, Assert.Single(flips).Flipper);
    }
}
