using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots count what each side loses to a sweep, with what the sentence before it destroys taken out
/// (CR 608.2c).</summary>
public sealed partial class GroupDamageSentencesInAGameTests
{
    private static void Seat(TestGame game, bool client) => game.SetAgent(game.Alice, client
        ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
        : new HeuristicBotAgent());

    private static Permanent[] Bears(TestGame game, Majik.Core.Players.Player owner, int count) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(owner, "Grizzly Bears")).ToArray();

    [Theory]
    [InlineData(false, "Star of Extinction", "RRRRRRR", true)]
    [InlineData(true, "Star of Extinction", "RRRRRRR", true)]
    [InlineData(false, "Star of Extinction", "RRRRRRR", false)]
    [InlineData(true, "Star of Extinction", "RRRRRRR", false)]
    [InlineData(false, "Devastate", "RRRRR", true)]
    [InlineData(true, "Devastate", "RRRRR", true)]
    [InlineData(false, "Devastate", "RRRRR", false)]
    [InlineData(true, "Devastate", "RRRRR", false)]
    [InlineData(false, "Scouring Sands", "RR", true)]
    [InlineData(true, "Scouring Sands", "RR", true)]
    [InlineData(false, "Scouring Sands", "RR", false)]
    [InlineData(true, "Scouring Sands", "RR", false)]
    public async Task ABotCastsTheSweepOnlyWhenTheOthersLoseMore(bool client, string name, string mana, bool theirs)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spell = Generated(game, name, game.Alice);
        game.Place(game.Bob, "Forest");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var owners = theirs ? game.Players.Skip(1).ToArray() : [game.Alice];
        foreach (var owner in owners)
            for (var i = 0; i < 3; i++) game.Place(owner, "Llanowar Elves");
        game.AddMana(game.Alice, mana);
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(theirs ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ABotCastsTheBattleshipOnlyWhenTheOthersLoseMore(bool client, bool theirs)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var ship = Generated(game, "Extinguisher Battleship", game.Alice);
        game.Place(game.Bob, "Sol Ring");
        Bears(game, theirs ? game.Bob : game.Alice, 3);
        game.AddMana(game.Alice, "RRRRRRRR");
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(theirs ? ZoneType.Battlefield : ZoneType.Hand, ship.Zone);
    }

    [Theory]
    [InlineData(false, "theirs")]
    [InlineData(true, "theirs")]
    [InlineData(false, "own")]
    [InlineData(true, "own")]
    [InlineData(false, "none")]
    [InlineData(true, "none")]
    public async Task ABotGivesUpTheFrostpyreOnlyForAGain(bool client, string creatures)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var pyre = (Permanent)Generated(game, "Surtland Frostpyre", game.Alice, ZoneType.Battlefield);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        if (creatures != "none") Bears(game, creatures == "theirs" ? game.Bob : game.Alice, 3);
        game.AddMana(game.Alice, "UURRR");
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(creatures == "theirs" ? ZoneType.Graveyard : ZoneType.Battlefield, pyre.Zone);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ABotNamesTheSmallestXThatKills(bool client, bool flyers)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Silklash Spider");
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest");
        var drake = flyers ? (Permanent)game.Place(game.Bob, "Wind Drake") : null;
        Bears(game, game.Bob, 2);
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        var spent = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsTapped);
        Assert.Equal(flyers ? 4 : 0, spent);
        if (drake is not null) Assert.Equal(ZoneType.Graveyard, drake.Zone);
    }

    // CR 603.5: the answer is given as the ability resolves, for the whole group.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ABotSweepsWithTheCyclingOnlyWhenTheOthersLoseMore(bool client, bool theirs)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var slice = Generated(game, "Slice and Dice", game.Alice);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var creatures = game.Players.Skip(theirs ? 1 : 0).Take(theirs ? 3 : 1)
            .Select(player => (Permanent)game.Place(player, "Llanowar Elves")).ToArray();
        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(slice.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling))));
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.All(creatures, creature => Assert.Equal(theirs ? ZoneType.Graveyard : ZoneType.Battlefield, creature.Zone));
    }

    // CR 508.5, 603.3: the sweep takes the creatures of the player attacked, so that is the player to attack.
    [Theory]
    [InlineData(false, "Swathcutter Giant")]
    [InlineData(true, "Swathcutter Giant")]
    [InlineData(false, "Scalding Salamander")]
    [InlineData(true, "Scalding Salamander")]
    public async Task ABotAttacksThePlayerItsAttackSweepTakesTheMostFrom(bool client, string name)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var attacker = (Permanent)Generated(game, name, game.Alice, ZoneType.Battlefield);
        attacker.HasSummoningSickness = false;
        for (var i = 0; i < 2; i++) game.Place(game.Carol, "Llanowar Elves");
        // Bob is the bigger threat, and cannot block: without the sweep he is the one to attack.
        ((Permanent)game.Place(game.Bob, "Shivan Dragon")).Tap();
        Seat(game, client);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
            : new HeuristicBotAgent();

        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice), [attacker]);

        Assert.Same(game.Carol, Assert.Single(plan.Attackers).DefendingPlayerOrPlaneswalker);
    }
}
