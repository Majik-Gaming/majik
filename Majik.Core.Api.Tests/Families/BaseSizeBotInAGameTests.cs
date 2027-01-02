using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BaseSizeBotInAGameTests
{
    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotCopiesABiggerEntrantAndDeclinesASmallerOne(bool client, int seats)
    {
        foreach (var grows in new[] { false, true })
        {
            using var game = Table(client, seats);
            var mimic = (Permanent)game.Place(game.Alice, "Eldrazi Mimic");
            game.Place(game.Players.Last(), "Air Elemental");
            var entrant = (Permanent)game.Place(game.Alice, grows ? "Juggernaut" : "Memnite", ZoneType.Hand);

            await game.EnterAsync(game.Alice, entrant);
            await game.ResolveAsync();

            Assert.Equal(grows ? (5, 3) : (2, 1), (mimic.GetEffectivePower(), mimic.GetEffectiveToughness()));
        }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotUsesMassDiminishOnlyAgainstAnImpendingLethalAttack(bool client, int seats)
    {
        foreach (var lethal in new[] { false, true })
        {
            using var game = Table(client, seats);
            var you = game.Alice;
            var attacker = (Permanent)game.Place(game.Players.Last(), "Air Elemental");
            var own = (Permanent)game.Place(you, "Grizzly Bears");
            you.SetLifeTotal(lethal ? 4 : 10);
            game.Place(you, "Island");
            game.Place(you, "Island");
            var spell = game.Place(you, "Mass Diminish", ZoneType.Hand);

            await game.RunTurnAsync(you);

            Assert.Equal(lethal ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
            Assert.Equal(lethal ? 1 : 4, attacker.GetEffectivePower());
            Assert.Equal(2, own.GetEffectivePower());
        }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task TheBotKeepsTheIslandUntappedWhenTheOnlyFlyerAlreadyHasZeroPower(bool client, int seats)
    {
        using var game = Table(client, seats);
        var you = game.Alice;
        var island = (Permanent)game.Place(you, "Island of Wak-Wak");
        game.Place(you, "Grizzly Bears");
        var flyer = (Permanent)game.Place(game.Players[^1], "Ornithopter");

        await game.RunTurnAsync(game.Players[^1]);

        Assert.Equal(0, flyer.GetEffectivePower());
        Assert.False(island.IsTapped);
    }

    private static TestGame Table(bool client, int seats)
    {
        static TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 10)]);
        var game = new TestGame(alice: Seat(), bob: Seat(), carol: seats == 4 ? Seat() : null, dave: seats == 4 ? Seat() : null);
        game.SetAgent(game.Alice, client
            ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Default")) : new HeuristicBotAgent());
        return game;
    }
}
