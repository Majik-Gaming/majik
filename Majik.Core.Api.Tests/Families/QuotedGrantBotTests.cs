using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class QuotedGrantBotTests
{
    [Theory]
    [InlineData(false, "spare")]
    [InlineData(false, "competing")]
    [InlineData(false, "no commander")]
    [InlineData(true, "spare")]
    [InlineData(true, "competing")]
    [InlineData(true, "no commander")]
    public async Task BotsSpendManaOnABackgroundWhenTheyHaveNoBetterPlay(bool client, string position)
    {
        var commander = position != "no commander";
        var seat = new TestSeat(Deck: Enumerable.Repeat("Plains", 12).ToArray(),
            Commanders: commander ? ["Elesh Norn, Grand Cenobite"] : null);
        using var game = new TestGame(seat, seat, seat, dave: seat,
            format: commander ? GameFormat.Commander : GameFormat.Modern);
        var you = game.Alice;
        SetBot(game, client);
        for (var i = 0; i < 3; i++) game.Place(you, "Plains");
        var background = game.Place(you, "Flaming Fist", ZoneType.Hand);
        var creature = position == "competing" ? game.Place(you, "Silvercoat Lion", ZoneType.Hand) : null;

        await game.RunTurnAsync(you);

        Assert.Equal(position == "spare" ? ZoneType.Battlefield : ZoneType.Hand, background.Zone);
        if (creature is not null) Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsCastABackgroundBesideASpellThatLeavesEnoughMana(bool client)
    {
        var far = new TestSeat(Deck: Enumerable.Repeat("Plains", 12).ToArray(), Commanders: ["Elesh Norn, Grand Cenobite"]);
        using var game = new TestGame(far, far, far, dave: far, format: GameFormat.Commander);
        var you = game.Alice;
        SetBot(game, client);
        for (var i = 0; i < 4; i++) game.Place(you, "Plains");
        var background = game.Place(you, "Flaming Fist", ZoneType.Hand);
        var creature = game.Place(you, "Silvercoat Lion", ZoneType.Hand);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(ZoneType.Battlefield, background.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsHoldPlagueSliverIfItWouldHurtTheirOwnSlivers(bool client)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Swamp", 12).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var you = game.Alice;
        SetBot(game, client);
        for (var i = 0; i < 5; i++)
        {
            game.Place(you, "Swamp");
            game.Place(you, "Metallic Sliver");
        }
        var sliver = game.Place(you, "Plague Sliver", ZoneType.Hand);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Hand, sliver.Zone);
    }

    private static void SetBot(TestGame game, bool client) => game.SetAgent(game.Alice, client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 37, Strategy: "heuristic"))
        : new HeuristicBotAgent());

    [Theory]
    [InlineData(false, 37)]
    [InlineData(false, 38)]
    [InlineData(true, 37)]
    [InlineData(true, 38)]
    public async Task BotsUseAQuotedGrantAndKeepAnUpkeepTaxOffTheirBoard(bool client, int seed)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Swamp", 12).ToArray(), Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, seat, seed, dave: seat, format: GameFormat.Commander);
        var you = game.Alice;
        var opponent = game.Players[^1];
        game.SetAgent(you, client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
            : new HeuristicBotAgent());
        game.Place(you, Assert.Single(game.CommandersOf(you)));
        foreach (var mana in new[] { "Swamp", "Swamp", "Swamp", "Swamp", "Swamp", "Island", "Island", "Island" })
            game.Place(you, mana);
        for (var i = 0; i < 4; i++) game.Place(you, "Darksteel Ingot");
        var opponentArtifact = game.Place(opponent, "Darksteel Ingot");
        var background = game.Place(you, "Agent of the Iron Throne", ZoneType.Hand);
        var aura = (Permanent)game.Place(you, "Relic Bane", ZoneType.Hand);
        var upkeepTax = game.Place(you, "Energy Flux", ZoneType.Hand);

        await game.RunTurnAsync(you);

        Assert.True(((Permanent)background).IsPresentOnBattlefield);
        Assert.Same(opponentArtifact, aura.AttachedTo);
        Assert.Equal(ZoneType.Hand, upkeepTax.Zone);
        var beforeUpkeep = opponent.LifeTotal;
        await game.RunTurnAsync(opponent);
        Assert.Equal(beforeUpkeep - 2, opponent.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsSpendTheLastUpkeepManaOnTheBetterPermanent(bool client)
    {
        const int seed = 37;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Swamp", 12).ToArray());
        using var game = new TestGame(seat, seat, seat, seed, dave: seat);
        var you = game.Alice;
        game.SetAgent(you, client
            ? new BotPlayerAgent(you, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
            : new HeuristicBotAgent());
        var valuable = game.Place(you, "Darksteel Ingot");
        var expendable = game.Place(you, "Ornithopter");
        game.Place(you, "Swamp");
        game.Place(game.Bob, "Energy Flux");

        await game.RunTurnAsync(you);

        Assert.True(valuable.IsPresentOnBattlefield);
        Assert.Equal(ZoneType.Graveyard, expendable.Zone);
    }
}
