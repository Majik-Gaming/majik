using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// Bots weigh what they sacrifice against what it buys (CR 701.21a), for any cost that takes a permanent the
/// player chooses. Every case is one real turn of the bot's, at two seats and at four.
/// </summary>
public sealed class SacrificeValueInAGameTests
{
    public static TheoryData<string, int> Bots => new()
    {
        { "heuristic", 2 }, { "heuristic", 4 }, { "engine", 2 }, { "engine", 4 }, { "mcts", 2 },
    };

    /// <summary>The client's bot. The search picks among the same offers but plans no lethal pump and answers no
    /// removal, and the engine's plain bot never acts in combat.</summary>
    public static TheoryData<string, int> Client => new() { { "heuristic", 2 }, { "heuristic", 4 } };

    public static TheoryData<string, int> Heuristics => new()
    {
        { "heuristic", 2 }, { "heuristic", 4 }, { "engine", 2 }, { "engine", 4 },
    };

    private static TestGame Game(int seats, int bobLife = 20, int? othersLife = null)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 8).ToArray());
        return seats == 2
            ? new TestGame(deck, new TestSeat(Life: bobLife))
            : new TestGame(deck, new TestSeat(Life: bobLife), new TestSeat(Life: othersLife),
                dave: new TestSeat(Life: othersLife));
    }

    private static Card Put(TestGame game, string name, Player? player = null, ZoneType zone = ZoneType.Battlefield) =>
        game.Place(player ?? game.Alice, name, zone);

    private static async Task Turn(TestGame game, string bot)
    {
        game.SetAgent(game.Alice, bot == "engine"
            ? new HeuristicBotAgent(cardRepository: Majik.Core.CardData.EmbeddedCardRepository.Shared)
            : new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: bot, RandomSeed: 7)));
        await game.RunTurnAsync(game.Alice);
    }

    private static void StillThere(params Card[] cards) =>
        cards.Should().OnlyContain(c => c.Zone == ZoneType.Battlefield, "nothing was worth giving up for so little");

    // ── The three reports ───────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task Atog_KeepsItsArtifacts_ForAPumpThatDoesNothing(string bot, int seats)
    {
        using var game = Game(seats);
        var atog = Put(game, "Atog");
        var overseer = Put(game, "Steel Overseer");
        var stone = Put(game, "Mind Stone");

        await Turn(game, bot);

        StillThere(atog, overseer, stone);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ArcboundRavager_IsNotSacrificedToItself(string bot, int seats)
    {
        using var game = Game(seats);
        var ravager = game.Enter(game.Alice, "Arcbound Ravager");
        var stone = Put(game, "Mind Stone");

        await Turn(game, bot);

        StillThere(ravager, stone);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task GoblinTrashmaster_DoesNotTradeAGoblinForItsOwnMindStone(string bot, int seats)
    {
        using var game = Game(seats);
        var trashmaster = Put(game, "Goblin Trashmaster");
        var guide = Put(game, "Goblin Guide");
        var stone = Put(game, "Mind Stone");

        await Turn(game, bot);

        StillThere(trashmaster, guide, stone);
    }

    // ── Lands and good permanents are not given up for a small gain ────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task VillageRites_IsNotCastByGivingUpAGoodCreature(string bot, int seats)
    {
        using var game = Game(seats);
        var goyf = Put(game, "Steel Leaf Champion");
        Put(game, "Swamp");
        var rites = Put(game, "Village Rites", zone: ZoneType.Hand);

        await Turn(game, bot);

        StillThere(goyf);
        rites.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ShardVolley_DoesNotCostALandForThreeToTheFace(string bot, int seats)
    {
        using var game = Game(seats);
        var mountain = Put(game, "Mountain");
        var other = Put(game, "Mountain");
        Put(game, "Shard Volley", zone: ZoneType.Hand);

        await Turn(game, bot);

        StillThere(mountain, other);
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ClawsOfGix_DoesNotEatCluesAndCreatures_ForOneLifeEach(string bot, int seats)
    {
        using var game = Game(seats);
        var claws = Put(game, "Claws of Gix");
        var bears = Put(game, "Grizzly Bears");
        var stone = Put(game, "Mind Stone");
        Put(game, "Wastes");

        await Turn(game, bot);

        StillThere(claws, bears, stone);
    }

    // ── It still sacrifices when that wins ─────────────────────────────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task GoblinBombardment_ThrowsEverything_WhenThatKills(string bot, int seats)
    {
        using var game = Game(seats, bobLife: 3);
        Put(game, "Goblin Bombardment");
        Put(game, "Grizzly Bears");
        Put(game, "Goblin Guide");
        Put(game, "Llanowar Elves");

        await Turn(game, bot);

        game.Bob.HasLost.Should().BeTrue("three creatures are three damage and Bob has three life");
    }

    [Theory]
    [MemberData(nameof(Client))]
    public async Task Atog_EatsItsArtifacts_WhenTheAttackThenKills(string bot, int seats)
    {
        // Every opponent is in reach, whichever the attack goes to.
        using var game = Game(seats, bobLife: 5, othersLife: 5);
        Put(game, "Atog");
        Put(game, "Mind Stone");
        Put(game, "Mind Stone");

        await Turn(game, bot);

        game.Players.Should().Contain(o => o.HasLost, "Atog attacks unblocked and two artifacts make it 5/6");
    }

    // ── It still sacrifices what is leaving anyway ─────────────────────

    [Theory]
    [MemberData(nameof(Heuristics))]
    public async Task AGoodCreatureAboutToBeExiled_PaysForTheDraw(string bot, int seats)
    {
        using var game = Game(seats);
        var champion = Put(game, "Steel Leaf Champion");
        Put(game, "Swamp");
        var rites = Put(game, "Village Rites", zone: ZoneType.Hand);
        var swords = Put(game, "Swords to Plowshares", game.Bob, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Bob, "W");
        (await game.CastAsync(game.Bob, swords, champion)).Should().BeTrue();

        await Turn(game, bot);

        champion.Zone.Should().Be(ZoneType.Graveyard, "given up before it was exiled");
        game.Alice.Zones.Hand.Count.Should().BeGreaterThanOrEqualTo(2, "two cards were drawn");
        rites.Zone.Should().Be(ZoneType.Graveyard);
    }

    // ── The least valuable legal object ────────────────────────────────

    [Theory]
    [MemberData(nameof(Heuristics))]
    public async Task BoneSplinters_GivesUpTheSmallest_ToDestroyTheBigCreature(string bot, int seats)
    {
        using var game = Game(seats);
        var champion = Put(game, "Steel Leaf Champion");
        var elves = Put(game, "Llanowar Elves");
        var bears = Put(game, "Memnite");
        var theirs = Put(game, "Primeval Titan", game.Bob);
        Put(game, "Swamp");
        Put(game, "Bone Splinters", zone: ZoneType.Hand);

        await Turn(game, bot);

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard, "a 0-cost 1/1 is the least of the three");
        StillThere(champion, elves);
    }

    // ── A free sacrifice is not repeated until the board is gone ───────

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task VisceraSeer_AndBombardment_DoNotEatTheBoard_ForNothing(string bot, int seats)
    {
        using var game = Game(seats);
        var seer = Put(game, "Viscera Seer");
        var bombardment = Put(game, "Goblin Bombardment");
        var bears = Put(game, "Grizzly Bears");
        var guide = Put(game, "Goblin Guide");
        var elves = Put(game, "Llanowar Elves");

        await Turn(game, bot);

        StillThere(seer, bombardment, bears, guide, elves);
    }

    // ── Its own attack is not cancelled ────────────────────────────────

    [Theory]
    [MemberData(nameof(Heuristics))]
    public async Task CarrionFeeder_DoesNotEatItsOwnAttacker(string bot, int seats)
    {
        using var game = Game(seats);
        Put(game, "Carrion Feeder");
        var titan = Put(game, "Primeval Titan");

        await Turn(game, bot);

        StillThere(titan);
        new[] { game.Bob }.Concat(game.Players.Skip(2)).Sum(o => 20 - o.LifeTotal).Should().BeGreaterThan(0);
    }
}
