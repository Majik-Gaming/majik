using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What changes between the trigger or the announcement and the damage: who attacks whom, who controls the
/// dealer, and what doubles or prevents its damage.</summary>
public sealed partial class GroupDamageSentencesInAGameTests
{
    /// <summary>CR 508.5a: each attacker has its own defending player.</summary>
    [Fact]
    public async Task TwoAttackersEachBurnTheirOwnDefendingPlayersCreatures()
    {
        using var game = Table(4);
        var giant = Attacker(game, "Swathcutter Giant");
        var ronin = Attacker(game, "Ronin Cliffrider");
        var creatures = OneEach(game);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(giant, game.Players[1]), new(ronin, game.Players[3])]));
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        var burned = hits.Where(hit => hit.DamageType == DamageType.Ability).ToArray();
        Assert.Equal(2, burned.Length);
        Assert.Same(creatures[1], Assert.Single(burned, hit => hit.SourceCard == giant).TargetCard);
        Assert.Same(creatures[3], Assert.Single(burned, hit => hit.SourceCard == ronin).TargetCard);
    }

    /// <summary>CR 508.5, 113.7a: the defending player stays the one the creature was attacking.</summary>
    [Theory]
    [InlineData("the attacker leaves")]
    [InlineData("the attacker is stolen")]
    [InlineData("the planeswalker is stolen")]
    public async Task TheDefendingPlayerStaysWhenTheAttackChangesInResponse(string change)
    {
        using var game = Table(4);
        var giant = Attacker(game, "Swathcutter Giant");
        var creatures = OneEach(game);
        var (foe, other) = (game.Players[2], game.Players[3]);
        var walker = Walker(game, foe);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(giant, change == "the planeswalker is stolen" ? walker : foe)]));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (change == "the attacker leaves") game.Leave(giant, ZoneType.Hand);
            else (change == "the attacker is stolen" ? giant : walker).SetController(other);
            return PriorityAction.Pass;
        });
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        OnlyTheirs(hits, creatures, foe, 1);
    }

    /// <summary>CR 508.5: the protector of an attacked battle is the defending player, not its controller.</summary>
    [Fact]
    public async Task AnAttackedBattlesProtectorIsTheDefendingPlayer()
    {
        using var game = Table(4);
        var giant = Attacker(game, "Swathcutter Giant");
        var creatures = OneEach(game);
        var siege = (Battle)await game.EnterAsync(game.Alice, "Invasion of Gobakhan");
        var protector = game.Players.Single(player => player.Id == siege.BattleProtectorId);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(giant, siege)]));
        // The defeated Siege may be cast transformed.
        game.Script(game.Alice).QueueYesNo(false);
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.NotSame(game.Alice, protector);
        OnlyTheirs(hits, creatures, protector, 1);
    }

    /// <summary>CR 120.4, 702.15b: players and permanents are hit in one event, so lifelink pays once. CR 109.5: "they" are
    /// the opponents of the ability's controller, also when the creature has changed sides since.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheChainwhirlerBurnsItsAbilitysOpponentsInOneEvent(int seats, bool stolen)
    {
        using var game = Table(seats);
        var goblin = (Permanent)Generated(game, "Goblin Chainwhirler", game.Alice);
        goblin.AddAbility(new KeywordAbility("Lifelink", goblin));
        var creatures = OneEach(game);
        var hits = game.Record<DamageDealtEvent>();
        var life = game.Record<LifeChangedEvent>();
        if (stolen)
            game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
            {
                if (Majik.Core.Stack.StackEntry.Unwrap(added.StackObject) is ITriggeredAbility) goblin.SetController(game.Bob);
            });

        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.CastAsync(game.Alice, goblin));
        await game.ResolveAsync();

        // Once stolen it is a creature of an opponent, and hits itself.
        var total = 2 * (seats - 1) + (stolen ? 1 : 0);
        Assert.Equal(total, hits.Count);
        Assert.Equal((0, stolen ? 1 : 0), (creatures[0].MarkedDamage, goblin.MarkedDamage));
        Assert.Equal(total, Assert.Single(life.Select(change => change.NewLife - change.PreviousLife), gained => gained > 0));
        Assert.Equal(stolen ? 20 : 20 + total, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task DoubleStrikeBurnsTheCreaturesTwice()
    {
        using var game = Table(4);
        var dragon = Attacker(game, "Shockmaw Dragon");
        dragon.AddAbility(new KeywordAbility("Double strike", dragon));
        var creatures = OneEach(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dragon, game.Players[2])]));
        var hits = game.Record<DamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        OnlyTheirs(hits, creatures, game.Players[2], 2);
    }

    /// <summary>CR 113.7a, 112.1: a cycled card deals its damage from the graveyard and is no spell; cast, it is one.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FireServantDoublesTheSweepThatIsCastButNotTheCycledOne(int seats)
    {
        using var game = Table(seats);
        await game.EnterAsync(game.Alice, "Fire Servant");
        var cycled = Generated(game, "Slice and Dice", game.Alice);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var creatures = OneEach(game);
        game.Script(game.Alice).QueueYesNo(true);
        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(cycled.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.All(creatures, creature => Assert.Equal(1, creature.MarkedDamage));

        game.AddMana(game.Alice, "RRRRRR");
        Assert.True(await game.CastAsync(game.Alice, Generated(game, "Slice and Dice", game.Alice)));
        await game.ResolveAsync();

        Assert.All(creatures, creature => Assert.Equal(1 + 8, creature.MarkedDamage));
    }

    /// <summary>CR 107.3a: each activation keeps the X announced for it.</summary>
    [Fact]
    public async Task TwoActivationsOnTheStackKeepTheirOwnX()
    {
        using var game = Table(4);
        var spider = (Permanent)Generated(game, "Silklash Spider", game.Alice, ZoneType.Battlefield);
        OneEach(game, flying: true);
        var ability = Assert.Single(spider.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "GGGGGGG");
        game.Script(game.Alice).QueueX(1);
        game.Script(game.Alice).QueueX(2);
        var hits = game.Record<DamageDealtEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal([2, 2, 2, 2, 1, 1, 1, 1], hits.Select(hit => hit.Amount));
    }

    /// <summary>CR 608.2c: a land that is a creature is gone before the group is read, so it is dealt nothing.</summary>
    [Theory]
    [InlineData("Star of Extinction", "RRRRRRR")]
    [InlineData("Devastate", "RRRRR")]
    [InlineData("Scorch the Fields", "RRRRR")]
    public async Task ACreatureLandThatIsDestroyedFirstIsNotHit(string name, string mana)
    {
        using var game = Table(4);
        var spell = Generated(game, name, game.Alice);
        CardDefinitionBuilder Human(string called) =>
            CardDefinition.Creature(called, "", 1, 30).WithSubtype(CardSubtype.Human);
        var land = Fixture(game, game.Bob, Human("Fixture Arbor").WithType(CardType.Land));
        var bystander = Fixture(game, game.Bob, Human("Fixture Soldier"));
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell, land));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Same(bystander, Assert.Single(hits, hit => hit.TargetCard is not null).TargetCard);
    }

    /// <summary>CR 704.5a: a bot finishes an opponent, and never itself, not even for a draw (CR 104.4a).</summary>
    [Theory]
    [InlineData(false, 1, 20, false)]
    [InlineData(true, 1, 20, false)]
    [InlineData(false, 20, 1, true)]
    [InlineData(true, 20, 1, true)]
    [InlineData(false, 1, 1, false)]
    [InlineData(true, 1, 1, false)]
    public async Task ABotAtOneLifeKeepsDevastate(bool client, int own, int theirs, bool casts)
    {
        using var game = new TestGame(alice: new(Life: own), bob: new(Life: theirs));
        var spell = Generated(game, "Devastate", game.Alice);
        game.Place(game.Bob, "Forest");
        for (var i = 0; i < 2; i++) game.Place(own == 1 ? game.Bob : game.Alice, "Llanowar Elves");
        game.AddMana(game.Alice, "RRRRR");
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
    }

    /// <summary>CR 615.1, 614.1a: a bot pays for X only when its damage arrives, and no more than it needs then.</summary>
    [Theory]
    [InlineData(false, "Bubble Matrix", 0)]
    [InlineData(true, "Bubble Matrix", 0)]
    [InlineData(false, "Furnace of Rath", 3)]
    public async Task ABotCountsWhatPreventsOrDoublesTheSpidersDamage(bool client, string standing, int lands)
    {
        using var game = Table(4);
        game.Place(game.Alice, "Silklash Spider");
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest");
        var drake = (Permanent)game.Place(game.Bob, "Wind Drake");
        await game.EnterAsync(game.Bob, standing);
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(lands, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsTapped));
        Assert.Equal(lands == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, drake.Zone);
    }

    /// <summary>CR 122.1c: a shield counter prevents the damage, though no replacement is registered for it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotDoesNotTakeACreatureWithAShieldCounterForDestroyed(bool client)
    {
        static void Shielded(TestGame game, Permanent creature) => CountersService.Add(creature, CounterType.Shield);

        Assert.Equal((0, ZoneType.Battlefield), await SpidersLandsForADrake(client, Shielded));
        Assert.Equal("Bob", await AttackedByTheGiant(client, Shielded));
    }

    /// <summary>CR 615.12, 702.16e: protection does not stop damage that can't be prevented.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotCountsAProtectedCreatureWhenDamageCantBePrevented(bool client)
    {
        static void Protected(TestGame game, Permanent creature)
        {
            creature.AddAbility(new ProtectionAbility("green"));
            creature.AddAbility(new ProtectionAbility("red"));
        }

        static void Unpreventable(TestGame game, Permanent creature)
        {
            Protected(game, creature);
            DamageFunnel.DamageCantBePreventedThisTurn(game.Services.Replacements);
        }

        Assert.Equal((0, ZoneType.Battlefield), await SpidersLandsForADrake(client, Protected));
        Assert.Equal((4, ZoneType.Graveyard), await SpidersLandsForADrake(client, Unpreventable));
        Assert.Equal("Bob", await AttackedByTheGiant(client, Protected));
        Assert.Equal("Carol", await AttackedByTheGiant(client, Unpreventable));
    }

    // How many lands a bot taps for Silklash Spider's X against one Wind Drake, and where the Drake is then. The lands
    // pay for one activation.
    private static async Task<(int Lands, ZoneType Drake)> SpidersLandsForADrake(bool client, Action<TestGame, Permanent> change)
    {
        using var game = Table(4);
        game.Place(game.Alice, "Silklash Spider");
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        var drake = (Permanent)game.Place(game.Bob, "Wind Drake");
        change(game, drake);
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        return (game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsTapped), drake.Zone);
    }

    // Whom a bot attacks with Swathcutter Giant: Carol for the two creatures its sweep takes, else Bob, the bigger threat.
    private static async Task<string> AttackedByTheGiant(bool client, Action<TestGame, Permanent> change)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var giant = (Permanent)Generated(game, "Swathcutter Giant", game.Alice, ZoneType.Battlefield);
        giant.HasSummoningSickness = false;
        ((Permanent)game.Place(game.Bob, "Shivan Dragon")).Tap();
        Seat(game, client);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        for (var i = 0; i < 2; i++) change(game, (Permanent)game.Place(game.Carol, "Llanowar Elves"));
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
            : new HeuristicBotAgent();

        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice), [giant]);

        return ((Player)Assert.Single(plan.Attackers).DefendingPlayerOrPlaneswalker).Name;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotKeepsItsManaWhenItsOwnFlyersAreWorthMore(bool client)
    {
        using var game = Table(4);
        game.Place(game.Alice, "Silklash Spider");
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Wind Drake");
        game.Place(game.Bob, "Wind Drake");
        Seat(game, client);

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(0, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsTapped));
    }

    /// <summary>A player the attack finishes is not given up for a richer sweep (CR 704.5a).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotKeepsALethalAttackOverARicherSweep(bool client)
    {
        using var game = new TestGame(bob: new(Life: 5), carol: new(), dave: new());
        var giant = (Permanent)Generated(game, "Swathcutter Giant", game.Alice, ZoneType.Battlefield);
        giant.HasSummoningSickness = false;
        for (var i = 0; i < 4; i++) ((Permanent)game.Place(game.Carol, "Llanowar Elves")).Tap();
        // Bob is the bigger threat, and the one in reach.
        ((Permanent)game.Place(game.Bob, "Shivan Dragon")).Tap();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var bot = client ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 173))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);

        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice), [giant]);

        Assert.Same(game.Bob, Assert.Single(plan.Attackers).DefendingPlayerOrPlaneswalker);
    }
}
