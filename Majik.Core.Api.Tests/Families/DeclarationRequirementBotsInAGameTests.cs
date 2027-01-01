using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots force a block (CR 509.1c) only for a fight their attacker wins, and name the creature it beats.</summary>
public sealed class DeclarationRequirementBotsInAGameTests
{
    public static TheoryData<bool, int> Tables() => new() { { false, 2 }, { true, 2 }, { false, 4 }, { true, 4 } };

    [Theory, MemberData(nameof(Tables))]
    public async Task AnActivationNamesTheBlockerItBeats(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = Ready(game, game.Alice, "Trumpeting Armodon");
        var large = Ready(game, game.Bob, "Craw Wurm");
        Lands(game, 2);
        await Offer(game, client);
        Assert.Equal(0, DeclarationWitness.Blocks(game, large, attacker));

        var small = Ready(game, game.Bob, "Grizzly Bears");
        await Offer(game, client);
        Assert.Equal(1, DeclarationWitness.Blocks(game, small, attacker));
        Assert.Equal(0, DeclarationWitness.Blocks(game, large, attacker));
    }

    [Theory, MemberData(nameof(Tables))]
    public async Task ASpellNamesTheBlockerAndTheAttackerThatBeatsIt(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        Ready(game, game.Alice, "Grizzly Bears");
        var winner = Ready(game, game.Alice, "Craw Wurm");
        var large = Ready(game, game.Bob, "Colossal Dreadmaw");
        var hunted = Ready(game, game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Hunt Down", ZoneType.Hand);
        Lands(game, 1);
        await Offer(game, client);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(1, DeclarationWitness.Blocks(game, hunted, winner));
        Assert.Equal(0, DeclarationWitness.Blocks(game, large, winner));
    }

    [Theory, MemberData(nameof(Tables))]
    public async Task ALureIsHeldWhenTheBlockersTogetherKillTheAttacker(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = Ready(game, game.Alice, "Hill Giant");
        var first = Ready(game, game.Bob, "Grizzly Bears");
        var second = Ready(game, game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Taunting Challenge", ZoneType.Hand);
        Lands(game, 3);
        await Offer(game, client);
        Assert.Equal(ZoneType.Hand, spell.Zone);

        second.Tap();
        await Offer(game, client);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(1, DeclarationWitness.Blocks(game, first, attacker));
    }

    [Theory, MemberData(nameof(Tables))]
    public async Task AShieldCounterMakesTheFightWorthNothing(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = Ready(game, game.Alice, "Trumpeting Armodon");
        var blocker = Ready(game, game.Bob, "Grizzly Bears");
        blocker.Counters.Add(CounterType.Shield, 1);
        Lands(game, 2);
        await Offer(game, client);
        Assert.Equal(0, DeclarationWitness.Blocks(game, blocker, attacker));
    }

    [Theory, MemberData(nameof(Tables))]
    public async Task AnEntryTriggerForcesOnlyABlockItsCreatureWins(bool client, int seats)
    {
        foreach (var beatable in new[] { true, false })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var large = Ready(game, game.Bob, "Craw Wurm");
            var small = beatable ? Ready(game, game.Bob, "Grizzly Bears") : null;
            game.SetTurn(game.Alice);
            game.SetAgent(game.Alice, Bot(game.Alice, client));
            var beetle = (Permanent)await game.EnterAsync(game.Alice, "Giant Ambush Beetle");
            await game.ResolveAsync();
            Assert.Equal(0, DeclarationWitness.Blocks(game, large, beetle));
            if (small is not null) Assert.Equal(1, DeclarationWitness.Blocks(game, small, beetle));
        }
    }

    [Theory, MemberData(nameof(Tables))]
    public async Task TwoInstructionsAreWeighedTogether(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = Ready(game, game.Alice, "Grizzly Bears");
        var large = Ready(game, game.Bob, "Craw Wurm");
        var spell = game.Place(game.Alice, "Feral Contest", ZoneType.Hand);
        Lands(game, 4);
        await Offer(game, client);
        Assert.Equal(ZoneType.Hand, spell.Zone);

        // The counter makes the difference: 3/3 against 2/2.
        var even = Ready(game, game.Bob, "Grizzly Bears");
        await Offer(game, client);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(1, attacker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, DeclarationWitness.Blocks(game, even, attacker));
        Assert.Equal(0, DeclarationWitness.Blocks(game, large, attacker));
    }

    // The bot asks this at every priority, so a board on which every fight is close must not multiply attackers by blockers.
    [Theory]
    [InlineData(false, "Craw Wurm"), InlineData(true, "Craw Wurm")]
    [InlineData(false, "Grizzly Bears"), InlineData(true, "Grizzly Bears")]
    public void TheQuestionGrowsWithTheBoardAndNotWithItsPairs(bool client, string foe)
    {
        var (small, large) = (Bytes(30), Bytes(100));
        Assert.True(large < 5 * small, $"{small} bytes at 30 creatures a side, {large} at 100.");

        long Bytes(int count)
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
            for (var i = 0; i < count; i++)
            {
                Ready(game, game.Alice, "Grizzly Bears");
                Ready(game, game.Bob, foe);
            }
            Ready(game, game.Alice, "Trumpeting Armodon");
            game.Place(game.Alice, "Hunt Down", ZoneType.Hand);
            game.Place(game.Alice, "Alluring Scent", ZoneType.Hand);
            Lands(game, 4);
            game.SetTurn(game.Alice);
            var bot = Bot(game.Alice, client);
            return AllocationMeasurement.MeasureBytes(() =>
                bot.ChoosePriorityActionAsync(game.Context(game.Alice)).GetAwaiter().GetResult()).ForGrowthBaseline();
        }
    }

    // CR 508.1d, 701.15b: goaded by one opponent and named by another, the attack that obeys all three is at the second.
    [Theory, InlineData(false), InlineData(true)]
    public async Task AGoadedCreatureWithANamedPlayerAttacksThatPlayer(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var siren = Ready(game, game.Alice, "Alluring Siren");
        var attacker = Ready(game, game.Bob, "Grizzly Bears");
        Ready(game, game.Alice, "Craw Wurm");
        game.SetTurn(game.Bob);
        Assert.True(await game.ActivateAsync(game.Alice, siren.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single(), attacker));
        await game.ResolveAsync();
        using (game.Game.EnterScope()) Assert.True(game.Game.Goad(game.Players[2], attacker));
        game.SetAgent(game.Bob, Bot(game.Bob, client));
        await game.RunTurnAsync(game.Bob, game.Context(game.Bob).TurnNumber);
        Assert.Equal([18, 20, 20, 20], game.Players.Select(player => player.LifeTotal));
    }

    [Theory, InlineData(7614, false), InlineData(7615, true)]
    public async Task FourBotsFinishAGameFullOfTheseCards(int seed, bool client)
    {
        string[] cards = ["Alluring Siren", "Bident of Thassa", "Boiling Blood", "Feral Contest", "Giant Ambush Beetle", "Goblin Diplomats",
            "Hunt Down", "Impetuous Devils", "Lurking Arynx", "Matsu-Tribe Decoy", "Rampant Elephant", "Taunting Challenge",
            "Trumpeting Armodon", "Turntimber Basilisk"];
        string[] lands = ["Forest", "Mountain", "Island", "Plains"];
        var seat = new TestSeat(Deck: [.. lands.SelectMany(land => Enumerable.Repeat(land, land == "Forest" ? 14 : 5)),
            .. cards.SelectMany(card => Enumerable.Repeat(card, 2))]);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat, playersGame: true);
        foreach (var player in game.Players) game.SetAgent(player, Bot(player, client));
        var casts = game.Record<SpellCastEvent>();
        var reversed = game.Record<CastReversedEvent>();

        var result = await game.PlayFromStartAsync(turns: 160).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Contains(casts, cast => cast.Spell is StackSpell spell && cards.Contains(spell.Card.Name));
        Assert.Empty(reversed);
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Midrange", Strategy: "heuristic", PrioritySearchEnabled: false))
        : new HeuristicBotAgent();

    private static async Task Offer(TestGame game, bool client)
    {
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        await game.ResolveAsync();
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static void Lands(TestGame game, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, "Forest");
    }
}
