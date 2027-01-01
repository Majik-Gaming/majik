using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>Both bots use Flametongue Yearling, Ghoulcaller's Chant, March of the Drowned, Restrain, Rith's Charm,
/// Phoenix of Ash and Sentinel's Eyes sensibly. The bot casts each itself.</summary>
public sealed class CharacteristicModesAndEscapeBotsInAGameTests
{
    private static IPlayerAgent Bot(TestGame game, bool desktop) => desktop
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 37, Strategy: "heuristic"))
        : new HeuristicBotAgent(AlternativeCostProbeRegistry.CreateDefault());

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 20).ToArray());
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    public static TheoryData<bool, int> Bots() => new() { { false, 2 }, { false, 4 }, { true, 2 }, { true, 4 } };

    private static void Lands(TestGame game, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    private static async Task PlayMain(TestGame game, bool desktop)
    {
        game.SetAgent(game.Alice, Bot(game, desktop));
        game.SetTurn(game.Alice, turn: 3);
        await game.ResolveAsync();
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task TheYearlingIsNotCastIntoItsOwnSide(bool desktop, int seats)
    {
        using var game = Table(seats);
        Lands(game, "Mountain", 6);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var yearling = game.Place(game.Alice, "Flametongue Yearling", ZoneType.Hand);

        await PlayMain(game, desktop);

        Assert.Equal(ZoneType.Hand, yearling.Zone);
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task TheYearlingIsKickedAsOftenAsItTakesToKill(bool desktop, int seats)
    {
        using var game = Table(seats);
        Lands(game, "Mountain", 6);
        var baloth = (Permanent)game.Place(game.Bob, "Rumbling Baloth");
        var yearling = (Permanent)game.Place(game.Alice, "Flametongue Yearling", ZoneType.Hand);

        await PlayMain(game, desktop);

        Assert.Equal(ZoneType.Battlefield, yearling.Zone);
        Assert.Equal(ZoneType.Graveyard, baloth.Zone);
        Assert.Equal(2, yearling.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task TheYearlingKillsWhatItCanWithoutAKicker(bool desktop, int seats)
    {
        using var game = Table(seats);
        Lands(game, "Mountain", 2);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var yearling = (Permanent)game.Place(game.Alice, "Flametongue Yearling", ZoneType.Hand);

        await PlayMain(game, desktop);

        Assert.Equal(ZoneType.Battlefield, yearling.Zone);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task TwoCardsComeBackRatherThanOne(bool desktop, int seats)
    {
        foreach (var (spell, witness) in new[] { ("Ghoulcaller's Chant", "Walking Corpse"), ("March of the Drowned", "Swab Goblin") })
        {
            using var game = Table(seats);
            Lands(game, "Swamp", 1);
            var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
            var two = new[] { game.Place(game.Alice, witness, ZoneType.Graveyard), game.Place(game.Alice, witness, ZoneType.Graveyard) };
            var card = game.Place(game.Alice, spell, ZoneType.Hand);

            await PlayMain(game, desktop);

            Assert.Equal(ZoneType.Graveyard, card.Zone);
            Assert.All(two, returned => Assert.NotEqual(ZoneType.Graveyard, returned.Zone));
            Assert.Equal(ZoneType.Graveyard, giant.Zone);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task RestrainStopsTheAttackerThatWouldHurtMost(bool desktop, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Lands(game, "Plains", 3);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var restrain = game.Place(you, "Restrain", ZoneType.Hand);
        game.SetAgent(you, Bot(game, desktop));
        game.Script(game.Bob).QueueAttackers(_ => new CombatPlan([new(bears, you), new(wurm, you)]));

        await game.RunTurnAsync(game.Bob, turn: 4);

        Assert.Equal(ZoneType.Graveyard, restrain.Zone);
        Assert.Equal(18, you.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task RestrainIsNotUsedAgainstOnesOwnAttacker(bool desktop, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Lands(game, "Plains", 3);
        game.Place(you, "Craw Wurm");
        var restrain = game.Place(you, "Restrain", ZoneType.Hand);
        game.SetAgent(you, Bot(game, desktop));

        await game.RunTurnAsync(you, turn: 3);

        Assert.Equal(ZoneType.Hand, restrain.Zone);
        Assert.Equal(14, game.Players.Where(player => player != you).Min(player => player.LifeTotal));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task RithsCharmStopsTheSpellThatWouldKill(bool desktop, int seats)
    {
        using var game = Table(seats);
        var (you, foe) = (game.Alice, game.Bob);
        you.SetLifeTotal(5);
        Lands(game, "Mountain", 1);
        Lands(game, "Forest", 1);
        Lands(game, "Plains", 1);
        var charm = game.Place(you, "Rith's Charm", ZoneType.Hand);
        var axe = game.Place(foe, "Lava Axe", ZoneType.Hand);
        game.SetAgent(you, Bot(game, desktop));
        game.SetTurn(foe);
        game.AddMana(foe, "{4}{R}");

        Assert.True(await game.CastAsync(foe, axe, you));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, charm.Zone);
        Assert.Equal(5, you.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task RithsCharmIsNotNamedForOnesOwnAttacker(bool desktop, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Lands(game, "Mountain", 1);
        Lands(game, "Forest", 1);
        Lands(game, "Plains", 1);
        game.Place(you, "Craw Wurm");
        game.Place(you, "Rith's Charm", ZoneType.Hand);
        game.SetAgent(you, Bot(game, desktop));

        await game.RunTurnAsync(you, turn: 3);

        Assert.Equal(14, game.Players.Where(player => player != you).Min(player => player.LifeTotal));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task RithsCharmMakesSaprolingsWhenNothingElseIsWorthIt(bool desktop, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Lands(game, "Mountain", 1);
        Lands(game, "Forest", 1);
        Lands(game, "Plains", 1);
        var charm = game.Place(you, "Rith's Charm", ZoneType.Hand);
        game.SetAgent(you, Bot(game, desktop));

        await game.RunTurnAsync(you, turn: 3);
        await game.RunTurnAsync(game.Bob, turn: 4);

        Assert.Equal(ZoneType.Graveyard, charm.Zone);
        Assert.Equal(3, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(body => body.IsToken));
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task RithsCharmDestroysALandThatIsWorthMore(bool desktop, int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        Lands(game, "Mountain", 1);
        Lands(game, "Forest", 1);
        Lands(game, "Plains", 1);
        for (var i = 0; i < 6; i++) game.Place(you, "Grizzly Bears");
        var before = game.Place(game.Bob, "Tropical Island");
        var cradle = game.Place(game.Bob, "Gaea's Cradle");
        var after = game.Place(game.Bob, "Tropical Island");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Grizzly Bears");
        var charm = game.Place(you, "Rith's Charm", ZoneType.Hand);

        await PlayMain(game, desktop);

        Assert.Equal(ZoneType.Graveyard, charm.Zone);
        Assert.Equal(ZoneType.Graveyard, cradle.Zone);
        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield), (before.Zone, after.Zone));
    }

    /// <summary>A land that pays one mana for two, or gives two once, is worth no more than another land: of Rain of Rust's
    /// modes the artifact's is the better one.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ALandThatGivesNoMoreThanOneManaIsNotWorthMore(bool desktop, int seats)
    {
        foreach (var name in new[] { "Fetid Heath", "Crystal Vein" })
        {
            using var game = Table(seats);
            Lands(game, "Mountain", 5);
            var land = game.Place(game.Bob, name);
            var ring = game.Place(game.Bob, "Sol Ring");
            game.Place(game.Alice, "Rain of Rust", ZoneType.Hand);

            await PlayMain(game, desktop);

            Assert.Equal((ZoneType.Battlefield, ZoneType.Graveyard), (land.Zone, ring.Zone));
        }
    }

    [Theory]
    [InlineData(false, "Phoenix of Ash", 3)]
    [InlineData(true, "Phoenix of Ash", 3)]
    [InlineData(false, "Sentinel's Eyes", 2)]
    [InlineData(true, "Sentinel's Eyes", 2)]
    public async Task TheEscapeIsUsedAndKeepsWhatCanStillBeCast(bool desktop, string name, int others)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            var you = game.Alice;
            Lands(game, "Mountain", 4);
            Lands(game, "Plains", 1);
            if (name == "Sentinel's Eyes") game.Place(you, "Grizzly Bears");
            var card = game.Place(you, name, ZoneType.Graveyard);
            var flashback = game.Place(you, "Think Twice", ZoneType.Graveyard);
            var rest = Enumerable.Range(0, others).Select(_ => game.Place(you, "Opt", ZoneType.Graveyard)).ToList();

            await PlayMain(game, desktop);

            Assert.Equal(ZoneType.Battlefield, card.Zone);
            Assert.All(rest, exiled => Assert.Equal(ZoneType.Exile, exiled.Zone));
            Assert.Equal(ZoneType.Graveyard, flashback.Zone);
        }
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task BothBotsFinishSeededGamesWithSeveralCopies(bool desktopFirst, int seats)
    {
        string[] names =
        [
            "Flametongue Yearling", "Ghoulcaller's Chant", "March of the Drowned", "Restrain", "Rith's Charm",
            "Phoenix of Ash", "Sentinel's Eyes",
        ];
        // Creature, Zombie and Pirate cards and fodder to exile: what the graveyard cards need from the first turn.
        foreach (var name in names)
            await ModalTriggersAndDamageBotGames.Play(name, desktopFirst, seats, arrange: static (game, player) =>
            {
                foreach (var card in new[] { "Walking Corpse", "Walking Corpse", "Swab Goblin", "Swab Goblin", "Opt", "Opt" })
                    game.Place(player, card, ZoneType.Graveyard);
            });
    }
}
