using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 508.1, 509.1, 611.3a, 613.6. The attack search asks about every set of attackers of one board. The passes
/// they share give the numbers a pass for each set gives, and there are no more of them for more attackers.</summary>
public sealed class SharedCombatForecastTests
{
    private static readonly string[] Asked =
        ["Flying", "Reach", "First strike", "Double strike", "Trample", "Vigilance", "Deathtouch", "Indestructible", "Lifelink", "Menace"];

    [Fact]
    public void FirstStrikeRecordsBothRelocatedPacketsOnTheGiant()
    {
        using var game = Board([], 0);
        var attacker = game.Place(game.Alice, new Creature("Trampling striker", "", 7, 7));
        attacker.AddAbility(new KeywordAbility("First strike"));
        attacker.AddAbility(new KeywordAbility("Trample"));
        var badger = (Permanent)game.Place(game.Bob, "Giant Badger");
        var giant = (Permanent)game.Place(game.Bob, "Palisade Giant");
        using var scope = game.Game.EnterScope();

        var plan = new BlockPlan([new(badger, attacker)]);
        var hits = new List<(Permanent Source, object Target, int Amount)>();
        var forecast = BlockCombatEval.ProjectDamage(plan, [attacker], defendingPlayer: game.Bob,
            recordDamage: (source, target, amount) => hits.Add((source, target, amount)));

        Assert.Equal(0, forecast.Through);
        Assert.Equal(0d, forecast.AttackersLost);
        Assert.Equal(PermanentWorth.CombatLoss(giant, 1), forecast.BlockersLost);
        Assert.Equal([(attacker, (object)giant, 4), (attacker, giant, 3), (badger, attacker, 4)], hits);
        Assert.Equal(0, BlockKeywordForecast.ForPair(attacker, badger).AttackDamage(attacker));
    }

    [Theory]
    [InlineData("Orcish Oriflamme", "Hardy Veteran", "Haunter of Nightveil", "Mesa Lynx")]
    [InlineData("Kitesail Corsair", "Crosswinds", "Intrepid Ace", "Castle Raptors")]
    [InlineData("Weakstone", "Kor Scythemaster", "Giant Tortoise", "Colossus, Steel Stalwart")]
    [InlineData("Berserkers' Onslaught", "Prickleboar", "Intrepid Ace", "Crosswinds")]
    [InlineData("Bello, Bard of the Brambles", "Thorned Moloch", "Tarmogoyf", "Glorious Anthem")]
    [InlineData("Unchained Berserker", "Grasping Scoundrel", "Hookblade Veteran", "Wildwood Geist")]
    [InlineData("Sinew Sliver", "Talon Sliver", "Goblin Chieftain", "Glorious Anthem")]
    [InlineData("Jetmir, Nexus of Revels", "Fury Sliver", "Weapons Trainer", "Bonesplitter")]
    public void EverySetOfAttackersReadsTheSameAsItsOwnPass(params string[] cards)
    {
        foreach (var opponentsTurn in new[] { false, true })
        {
            using var game = Board(cards, cards.Length);
            using var scope = game.Game.EnterScope();
            var seat = opponentsTurn ? game.Bob : game.Alice;
            var shared = StaticCombatPolicy.For(seat, forecastAttack: true)!;
            var single = StaticCombatPolicy.For(seat, forecastAttack: true, separate: false)!;
            var creatures = game.Players.SelectMany(p => p.Zones.Battlefield.CardsView.Creatures()).ToArray();
            var able = creatures.Where(c => c.Controller == seat).ToArray();
            var others = creatures.Where(c => c.Controller != seat).ToArray();

            var sets = 1 << able.Length;
            for (var mask = 1; mask < sets; mask++)
            {
                var attack = able.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
                var (a, b) = (shared.After(attack), single.After(attack));
                Same(a, b);
                var plan = new BlockPlan([.. others.Take(attack.Length).Select((blocker, i) => new BlockerDeclaration(blocker, attack[i]))]);
                Same(a.WithBlocks(plan), b.WithBlocks(plan));
                var gone = new HashSet<Permanent> { others[mask % others.Length], attack[0] };
                Same(a.WithBlocks(plan).Without(gone), b.WithBlocks(plan).Without(gone), gone);
            }
            // Nobody declared, everyone attacking, everyone in combat, and the board as it is; then one for each departure.
            Assert.InRange(shared.Passes, 1, 4 + sets);
            Assert.True(single.Passes > sets);

            void Same(StaticCombatPolicy.Projection a, StaticCombatPolicy.Projection b,
                IReadOnlySet<Permanent>? gone = null)
            {
                foreach (var creature in creatures)
                {
                    if (gone?.Contains(creature) == true) continue;
                    Assert.Equal((creature.Name, b.SizeDelta(creature)), (creature.Name, a.SizeDelta(creature)));
                    foreach (var keyword in Asked)
                        Assert.Equal((creature.Name, keyword, b.Has(creature, keyword)), (creature.Name, keyword, a.Has(creature, keyword)));
                }
            }
        }
    }

    [Theory]
    [InlineData("Orcish Oriflamme", 3)]
    [InlineData("Kitesail Corsair", 3)]
    [InlineData("Weakstone", 3)]
    [InlineData("Intrepid Ace", 4)]
    public void MoreAttackersNeedNoMorePasses(string source, int limit)
    {
        foreach (var attackers in new[] { 2, 8 })
        {
            using var game = Board([source], attackers);
            using var scope = game.Game.EnterScope();
            var policy = StaticCombatPolicy.For(game.Alice, forecastAttack: true)!;
            var able = game.Alice.Zones.Battlefield.CardsView.Creatures().ToArray();
            var blocker = game.Bob.Zones.Battlefield.CardsView.Creatures().First();
            for (var mask = 1; mask < 1 << able.Length; mask++)
            {
                var attack = able.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
                var after = policy.After(attack);
                foreach (var attacker in attack)
                {
                    after.SizeDelta(attacker);
                    after.WithBlocks(new BlockPlan([new(blocker, attacker)])).SizeDelta(blocker);
                }
            }
            Assert.InRange(policy.Passes, 1, limit);
        }
    }

    [Theory]
    [InlineData("Hardy Veteran")]
    [InlineData("K'vort-Class Raider")]
    [InlineData("Mesa Lynx")]
    public void ABonusThatAsksOnlyForTheTurnNeedsNoForecastInThatTurn(string source)
    {
        using var game = Board([source], 2);
        using var scope = game.Game.EnterScope();
        Assert.Null(StaticCombatPolicy.For(game.Alice, forecastAttack: true));
        Assert.Null(StaticCombatPolicy.For(game.Alice));
        Assert.NotNull(StaticCombatPolicy.For(game.Bob, forecastAttack: true));
    }

    [Theory]
    [InlineData("Glorious Anthem")]
    [InlineData("Goblin Chieftain")]
    public void EightAttackersBesideAGroupBonusNeedNoForecastWithoutAnEarlyDamageStep(string source)
    {
        using var game = Board([source], 8);
        using var scope = game.Game.EnterScope();

        Assert.Null(StaticCombatPolicy.For(game.Alice));
    }

    /// <summary>CR 508.1a, 508.1f. An attack taps creatures. It changes a count of untapped lands, and combat takes a
    /// counted land away, only while a land is a creature.</summary>
    [Theory]
    [InlineData("Scoria Cat")]
    [InlineData("Fen Stalker")]
    [InlineData("Wild Nacatl")]
    [InlineData("Woolly Mammoths")]
    [InlineData("Skyshroud Elite")]
    public void ACountOfLandsNeedsAForecastOnlyBesideALandThatIsACreature(string source)
    {
        using var game = Board([source], 8);
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Youthful Knight");
        using var scope = game.Game.EnterScope();
        Assert.Null(StaticCombatPolicy.For(game.Alice, forecastAttack: true));

        game.Place(game.Alice, "Dryad Arbor");
        Assert.NotNull(StaticCombatPolicy.For(game.Alice, forecastAttack: true));
    }

    [Fact]
    public void TheLastUntappedLandCanAttack()
    {
        using var game = Board(["Scoria Cat", "Dryad Arbor"], 0);
        using var scope = game.Game.EnterScope();
        var creatures = game.Alice.Zones.Battlefield.CardsView.Creatures().ToArray();
        var cat = creatures.Single(card => card.Name == "Scoria Cat");

        var policy = StaticCombatPolicy.For(game.Alice, forecastAttack: true)!;
        Assert.Equal((0, 0), policy.After([cat]).SizeDelta(cat));
        Assert.Equal((3, 3), policy.After(creatures).SizeDelta(cat));
    }

    /// <summary>CR 510.4, 611.3a. The creature left alone gets the bonus before regular damage.</summary>
    [Fact]
    public void TheOnlyCreatureLeftAfterTheEarlyStepGetsTheBonusForRegularDamage()
    {
        using var game = Board(["Homicidal Seclusion"], 2);
        using var scope = game.Game.EnterScope();
        var attackers = game.Alice.Zones.Battlefield.CardsView.Creatures().ToArray();
        var knight = (Permanent)game.Place(game.Bob, "Youthful Knight");
        var blocks = new BlockPlan([new(knight, attackers[0])]);

        var forecast = StaticCombatPolicy.For(game.Alice)!.After(attackers, blocks);
        Assert.Equal(2, forecast.Damage(attackers[1]));
        Assert.Equal(5, BlockCombatEval.ProjectDamage(blocks, attackers, combat: forecast).Through);
    }

    [Fact]
    public void LosingAGroupSourceInTheEarlyStepChangesTheRegularDamage()
    {
        using var game = Board(["Goblin Chieftain"], 8);
        using var scope = game.Game.EnterScope();
        var chieftain = game.Alice.Zones.Battlefield.CardsView.Creatures().Single(card => card.Name == "Goblin Chieftain");
        var goblin = (Permanent)game.Place(game.Alice, "Goblin Piker");
        var knight = (Permanent)game.Place(game.Bob, "Youthful Knight");
        Permanent[] attackers = [chieftain, goblin];
        var blocks = new BlockPlan([new(knight, chieftain)]);
        var policy = StaticCombatPolicy.For(game.Alice);
        Assert.NotNull(policy);

        var forecast = policy.After(attackers, blocks);
        Assert.Equal(3, forecast.Damage(goblin));
        Assert.Equal(2, BlockCombatEval.ProjectDamage(blocks, attackers, combat: forecast).Through);
    }

    [Fact]
    public void LosingACountedCreatureLowersDamageWhileTheGroupSourceStaysOutOfCombat()
    {
        using var game = Board(["Jetmir, Nexus of Revels"], 0);
        using var scope = game.Game.EnterScope();
        var jetmir = game.Alice.Zones.Battlefield.CardsView.Creatures().Single();
        jetmir.Tap();
        var blocked = (Permanent)game.Place(game.Alice, "Goblin Piker");
        var unblocked = (Permanent)game.Place(game.Alice, "Goblin Piker");
        blocked.ClearSummoningSickness();
        unblocked.ClearSummoningSickness();
        var knight = (Permanent)game.Place(game.Bob, "Youthful Knight");
        Permanent[] attackers = [blocked, unblocked];
        var blocks = new BlockPlan([new(knight, blocked)]);
        var policy = StaticCombatPolicy.For(game.Alice);
        Assert.NotNull(policy);

        var forecast = policy.After(attackers, blocks);
        Assert.Equal(3, forecast.Damage(unblocked));
        Assert.Equal(2, BlockCombatEval.ProjectDamage(blocks, attackers, combat: forecast).Through);
    }

    [Fact]
    public void AttacksThatDifferOnlyInWhoAttacksShareThePassAfterALordHasDied()
    {
        using var game = Board(["Goblin Chieftain"], 8);
        game.Place(game.Bob, "Youthful Knight");
        using var scope = game.Game.EnterScope();
        var policy = StaticCombatPolicy.For(game.Alice)!;
        var able = game.Alice.Zones.Battlefield.CardsView.Creatures().ToArray();
        var lord = able.Single(creature => creature.Name == "Goblin Chieftain");
        var other = able.First(creature => creature != lord);
        for (var mask = 1; mask < 1 << able.Length; mask++)
            policy.After([.. able.Where((_, i) => (mask & (1 << i)) != 0)]).Without(new HashSet<Permanent> { lord }).SizeDelta(other);
        Assert.InRange(policy.Passes, 1, 2);
    }

    [Fact]
    public void AnAttackSearchBesideAnOlderAttackBonusPaysForAFewPassesOnly()
    {
        AllocationMeasurement.Samples Measure(string? source)
        {
            using var game = Board(source is null ? [] : [source], 8);
            using var scope = game.Game.EnterScope();
            var attackers = game.Alice.Zones.Battlefield.CardsView.Creatures().ToArray();
            return AllocationMeasurement.MeasureBytes(() => CombatSearch.FindBestAttackPlan(game.Alice, game.Bob, attackers,
                ArchetypeWeights.Burn, CombatSearch.DefaultWorkBudget));
        }

        var without = Measure(null).ForGrowthBaseline();
        // Measured: 1.7 MB more, against 33 MB with a pass for each of the 255 attacks.
        Measure("Orcish Oriflamme").AtMost(without + 4_000_000);
    }

    [Fact]
    public void AFourSeatBotSeesThatItsAttackersWillFly()
    {
        using var game = new TestGame(bob: new() { Life = 4 }, carol: new(), dave: new());
        var fish = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Alice, "Kitesail Corsair")).ToArray();
        foreach (var one in fish) one.ClearSummoningSickness();
        for (var i = 0; i < 3; i++) game.Place(game.Bob, new Creature("Ground Guard", "", 0, 6));
        foreach (var player in game.Players) game.Place(player, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        var request = new AttackRequest(game.Alice, fish, game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        var plan = new CombatPolicy(ArchetypeWeights.Burn).PickAttackers(game.Context(game.Alice).Declaring(request), game.Alice, fish);

        Assert.Equal(2, plan.Attackers.Count);
        Assert.All(plan.Attackers, attack => Assert.Same(game.Bob, attack.DefendingPlayerOrPlaneswalker));
    }

    [Fact]
    public void ACopiedGameForecastsAsItsParentDoes()
    {
        using var game = Board(["Kitesail Corsair"], 2);
        var copy = GameStateCloner.Clone(game.Players);
        var corsair = game.Alice.Zones.Battlefield.CardsView.Creatures().First(c => c.Name == "Kitesail Corsair");
        var copied = (Permanent)copy.CardMap[corsair.InstanceId];
        using var scope = copied.Controller!.Game!.EnterScope();

        var policy = StaticCombatPolicy.For(copied.Controller, forecastAttack: true);

        Assert.NotNull(policy);
        Assert.True(policy.After([copied]).Has(copied, "Flying"));
        Assert.False(copied.HasEffectiveKeyword("Flying"));
    }

    [Fact]
    public void ACreatureWithoutItsAbilitiesGetsNoAttackBonusInTheForecast()
    {
        using var game = Board(["Kitesail Corsair"], 2);
        using var scope = game.Game.EnterScope();
        var corsair = game.Alice.Zones.Battlefield.CardsView.Creatures().First(c => c.Name == "Kitesail Corsair");

        game.Services.Effects.Register(AbilityEffects.LoseAll(corsair));

        var after = StaticCombatPolicy.For(game.Alice, forecastAttack: true)?.After([corsair]);

        Assert.False(after?.Has(corsair, "Flying") ?? false);
        LiveAttack.Declare(game.Alice, game.Bob, corsair);
        Assert.False(corsair.HasEffectiveKeyword("Flying"));
    }

    private static TestGame Board(string[] cards, int creatures)
    {
        var game = new TestGame();
        foreach (var card in cards)
            foreach (var player in new[] { game.Alice, game.Bob })
                if (player == game.Alice || cards.Length > 1) game.Place(player, card);
        for (var i = 0; i < creatures; i++)
        {
            var mine = game.Place(game.Alice, new Creature("Attacker " + i, "", 1 + i % 3, 2 + i % 2));
            if (i % 3 == 0) mine.AddAbility(new KeywordAbility("Vigilance"));
            if (i < 4) game.Place(game.Bob, new Creature("Blocker " + i, "", 1 + i % 3, 3));
        }
        foreach (var creature in game.Alice.Zones.Battlefield.CardsView.Creatures()) creature.ClearSummoningSickness();
        for (var i = 0; i < 6; i++) game.Place(game.Alice, i % 2 == 0 ? "Grizzly Bears" : "Sol Ring", ZoneType.Graveyard);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        return game;
    }
}
