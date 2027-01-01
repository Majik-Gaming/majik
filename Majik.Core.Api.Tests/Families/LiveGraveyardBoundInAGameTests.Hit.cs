using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LiveGraveyardBoundInAGameTests
{
    private const string One = "Savannah Lions";
    private const string Three = "Centaur Courser";
    private const string Five = "Serra Angel";

    // CR 603.3d: the bound of "that much damage" has a number before the hit, the damage this hit would deal (CR 510.1a).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForecastOfAnOpenHitCountsOnlyTheCardsThatHitCouldReturn(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        game.Place(you, Five, ZoneType.Graveyard);
        using var scope = game.Game.EnterScope();

        Assert.Equal(0, AttackRewardPolicy.OnOpenHit(source, game.Bob));

        game.Place(you, Three, ZoneType.Graveyard);
        var three = AttackRewardPolicy.OnOpenHit(source, game.Bob);
        Assert.True(three > 0);

        source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        Assert.True(AttackRewardPolicy.OnOpenHit(source, game.Bob) > three, "a 5/5 reaches the card with mana value five");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForecastReadsTheDamageThatIsDoubled(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        game.Place(you, Five, ZoneType.Graveyard);
        using var scope = game.Game.EnterScope();
        Assert.Equal(0, AttackRewardPolicy.OnOpenHit(source, game.Bob));

        game.Place(you, "Furnace of Rath");

        Assert.True(AttackRewardPolicy.OnOpenHit(source, game.Bob) > 0, "six damage reaches the card with mana value five");
    }

    // CR 702.19b: the damage that tramples over a blocker is the number the block is judged by.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForecastOfABlockedHitCountsByTheDamageThatGetsThrough(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        game.Place(you, Three, ZoneType.Graveyard);
        using var scope = game.Game.EnterScope();

        Assert.Equal(0, CombatHitBlockValue.For(game.Bob, source, 2).Points);
        Assert.True(CombatHitBlockValue.For(game.Bob, source, 3).Points > 0, "three damage reaches it, at the defender's cost");
    }

    // Both bots, on the attacker's side and on the blocker's, judge the hit and then choose among the cards it reaches.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ABotAttacksWithItAndReturnsTheBestCardItsHitReaches(bool client, bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        var one = game.Place(you, One, ZoneType.Graveyard);
        var three = game.Place(you, Three, ZoneType.Graveyard);
        var five = game.Place(you, Five, ZoneType.Graveyard);
        source.ClearSummoningSickness();
        game.SetTurn(you);
        game.SetAgent(you, Bot(client, you));

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, three.Zone);
        Assert.Equal(ZoneType.Graveyard, five.Zone);
        Assert.Equal(ZoneType.Graveyard, one.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ABotBlocksAnOpponentsCopyOfItAndTheGameGoesOn(bool client, bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        var one = game.Place(you, One, ZoneType.Graveyard);
        var three = game.Place(you, Three, ZoneType.Graveyard);
        var bot = game.Bob;
        game.Place(bot, "Raging Goblin");
        game.Place(bot, "Grizzly Bears");
        game.Script(you).QueueTargets([one]);
        game.Script(you).QueueYesNo(true);
        game.SetAgent(bot, Bot(client, bot));
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, three.Zone);
    }

    // CR 603.3d, 608.2b: a player is offered the cards with no greater mana value than the damage dealt; the number stays
    // that firing's, also when the source has shrunk or left before the ability resolves.
    [Theory]
    [InlineData(false, "")]
    [InlineData(false, "Disfigure")]
    [InlineData(false, "Swords to Plowshares")]
    [InlineData(true, "")]
    [InlineData(true, "Disfigure")]
    [InlineData(true, "Swords to Plowshares")]
    public async Task APlayerIsOfferedTheSmallerAndTheEqualCardAndTheNumberStays(bool fourSeats, string response)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        var one = game.Place(you, One, ZoneType.Graveyard);
        var three = game.Place(you, Three, ZoneType.Graveyard);
        var five = game.Place(you, Five, ZoneType.Graveyard);
        var answer = response.Length == 0 ? null : game.Place(you, response, ZoneType.Hand);
        game.Script(you).QueueTargets([three]);
        game.Script(you).QueueYesNo(true);
        if (answer is not null)
            game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                Assert.Single(game.Services.Stack.OnStack());
                game.AddMana(you, response == "Disfigure" ? "B" : "W");
                game.Script(you).QueueTargets([source]);
                return new PriorityAction.CastSpell(answer, [source]);
            });
        Attack(game, source);

        await game.RunTurnAsync(you);

        var request = Assert.Single(game.Script(you).TargetRequestsSeen, seen => seen.LegalCandidates.Contains(one));
        Assert.Equal(new object[] { one, three }.ToHashSet(), request.LegalCandidates.ToHashSet());
        Assert.Equal(ZoneType.Battlefield, three.Zone);
        Assert.Equal(ZoneType.Graveyard, five.Zone);
    }

    // CR 702.4b: two hits, each with its own number.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EachHitOfADoubleStrikeHasItsOwnNumber(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = Assert.IsAssignableFrom<Permanent>(game.Place(you, Warsinger));
        var shrieker = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Fireshrieker"));
        using (game.Game.EnterScope()) shrieker.AttachTo(source);
        var one = game.Place(you, One, ZoneType.Graveyard);
        var three = game.Place(you, Three, ZoneType.Graveyard);
        var five = game.Place(you, Five, ZoneType.Graveyard);
        var growth = game.Place(you, "Giant Growth", ZoneType.Hand);
        game.Script(you).QueueTargets([three]);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.AddMana(you, "G");
            game.Script(you).QueueTargets([source]);
            game.Script(you).QueueTargets([five]);
            game.Script(you).QueueYesNo(true);
            return new PriorityAction.CastSpell(growth, [source]);
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        var requests = game.Script(you).TargetRequestsSeen.Where(seen => seen.LegalCandidates.Contains(one)).ToArray();
        Assert.Equal(2, requests.Length);
        Assert.Equal(new object[] { one, three }.ToHashSet(), requests[0].LegalCandidates.ToHashSet());
        Assert.Equal(new object[] { one, five }.ToHashSet(), requests[1].LegalCandidates.ToHashSet());
        Assert.Equal(ZoneType.Battlefield, three.Zone);
        Assert.Equal(ZoneType.Battlefield, five.Zone);
    }

    // The other bound that is a number of its event: a spell's mana value (CR 202.3).
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ABotReturnsWithinTheSpellsManaValue(bool client, bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        game.Place(you, "Hammerhead Tyrant");
        var within = game.Place(game.Bob, "Grizzly Bears");
        var above = game.Place(game.Bob, Five);
        var spell = game.Place(you, "Divination", ZoneType.Hand);
        game.SetTurn(you);
        for (var i = 0; i < 3; i++) game.Place(you, "Island");
        game.SetAgent(you, Bot(client, you));

        await game.RunTurnAsync(you);

        Assert.NotEqual(ZoneType.Hand, spell.Zone);
        // The engine's own bot takes no more targets than an "up to" slot forces, so only the client's bot returns here.
        if (client) Assert.Equal(ZoneType.Hand, within.Zone);
        Assert.Equal(ZoneType.Battlefield, above.Zone);
    }

    private static IPlayerAgent Bot(bool client, Player seat) =>
        client ? new BotPlayerAgent(seat, new BotConfig("Midrange", RandomSeed: 7)) : new HeuristicBotAgent();
}
