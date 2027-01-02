using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Player = Majik.Core.Players.Player;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots with life gained or lost equal to an amount: what they never throw away, when they take it, and
/// whom they aim it at.</summary>
public sealed class CountedLifeBotsInAGameTests
{
    private static readonly string[] Deck = [.. Enumerable.Repeat("Wastes", 12)];

    public static TheoryData<int, bool> Tables => new() { { 2, false }, { 2, true }, { 4, false }, { 4, true } };

    public static IEnumerable<object[]> GivenUpOnce =>
        from table in Tables
        from row in new (string Name, int Life, int Lost, bool Used)[]
        {
            ("Children of Korlis", 20, 0, false), ("Children of Korlis", 33, 2, false), ("Children of Korlis", 6, 8, true),
            ("Tainted Sigil", 20, 0, false), ("Tainted Sigil", 33, 2, false), ("Tainted Sigil", 6, 8, true),
        }
        select new object[] { table[0], table[1], row.Name, row.Life, row.Lost, row.Used };

    private static TestGame Table(int seats, bool client, int life, int carolsLife = 20)
    {
        var seat = new TestSeat(20, Deck);
        var game = new TestGame(new TestSeat(life, Deck), seat, seats > 2 ? new TestSeat(carolsLife, Deck) : null, 11,
            dave: seats > 3 ? seat : null);
        foreach (var (player, index) in game.Players.Select((player, index) => (player, index)))
            game.SetAgent(player, Bot(player, client, 11 + index));
        return game;
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();

    private static void Lands(TestGame game, string name, int count)
    {
        for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task TheBotNeverDestroysAPermanentWhoseManaValueItCannotPayInLife(int seats, bool client)
    {
        // A loss of six at three life (CR 119.3, 704.5a); at six life only the smaller permanent leaves two.
        using var alone = Table(seats, client, life: 3);
        Lands(alone, "Swamp", 3);
        alone.Place(alone.Bob, "Colossal Dreadmaw");
        var held = alone.Place(alone.Alice, "Feed the Swarm", ZoneType.Hand);
        await alone.PlayOnAsync(alone.Alice, turn: 1, lastTurn: 1).WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Hand, held.Zone);
        Assert.Equal(3, alone.Alice.LifeTotal);

        using var choice = Table(seats, client, life: 6);
        Lands(choice, "Swamp", 3);
        var larger = choice.Place(choice.Bob, "Colossal Dreadmaw");
        var smaller = choice.Place(choice.Bob, "Hill Giant");
        choice.Place(choice.Alice, "Feed the Swarm", ZoneType.Hand);
        await choice.PlayOnAsync(choice.Alice, turn: 1, lastTurn: 1).WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Battlefield, larger.Zone);
        Assert.Equal(ZoneType.Graveyard, smaller.Zone);
        Assert.Equal(2, choice.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotDestroysTheCreatureWhoseLossFinishesItsController(bool client)
    {
        using var game = Table(4, client, life: 20, carolsLife: 6);
        Lands(game, "Swamp", 7);
        var larger = game.Place(game.Bob, "Colossal Dreadmaw");
        var finishing = game.Place(game.Carol, "Hill Giant");
        game.Place(game.Alice, "Phthisis", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1).WaitAsync(HangGuard.Bound);

        Assert.Same(finishing, Assert.Single(Assert.IsType<Spell>(Assert.Single(casts).Spell).ChosenTargets));
        Assert.Equal(ZoneType.Battlefield, larger.Zone);
        Assert.True(game.Carol.HasLost);
    }

    [Theory]
    [MemberData(nameof(GivenUpOnce))]
    public async Task APermanentGivenUpOnceForLostLifeWaitsForAnAmountWorthIt(int seats, bool client, string name, int life,
        int lost, bool used)
    {
        using var game = Table(seats, client, life + lost);
        var source = game.Place(game.Alice, name);
        using (game.Game.EnterScope()) Fx.LoseLife(game.Alice, lost);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1).WaitAsync(HangGuard.Bound);

        Assert.Equal(used ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
        Assert.Equal(life + (used ? lost : 0), game.Alice.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task APermanentOnItsWayOutIsGivenUpForTheLifeLostButNotForNothing(int seats, bool client)
    {
        foreach (var lost in new[] { 0, 3 })
        {
            using var table = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            game.SetTurn(game.Bob);
            game.SetAgent(game.Alice, Bot(game.Alice, client, 3));
            var source = (Permanent)game.Place(game.Alice, "Children of Korlis");
            using (game.Game.EnterScope()) Fx.LoseLife(game.Alice, lost);

            await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", source);
            await game.ResolveAsync();

            Assert.Equal(ZoneType.Graveyard, source.Zone);
            Assert.Equal(20, game.Alice.LifeTotal);
        }
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task TheBlockerIsSacrificedWhenItsToughnessIsWhatTheBotSurvivesTheAttackWith(int seats, bool client)
    {
        using var game = Table(seats, client, life: 2);
        game.Place(game.Alice, "Diamond Valley");
        var wall = game.Place(game.Alice, "Wall of Stone");
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Hill Giant");

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 2).WaitAsync(HangGuard.Bound);

        // 2 + 8 - 3: the blocked attacker stays blocked (CR 509.1h).
        Assert.Equal(ZoneType.Graveyard, wall.Zone);
        Assert.Equal(7, game.Alice.LifeTotal);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task ALargeToughnessIsNotSoldAtAHealthyLifeTotal(int seats, bool client)
    {
        using var game = Table(seats, client, life: 20);
        game.Place(game.Alice, "Diamond Valley");
        var wall = game.Place(game.Alice, "Wall of Stone");

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 3).WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Battlefield, wall.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
    }
}
