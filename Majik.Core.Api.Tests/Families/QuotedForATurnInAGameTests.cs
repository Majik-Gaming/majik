using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The abilities a spell, an activation or a trigger lends for a turn, used in real games at two and four seats. The
/// recipients are fixed as it resolves and keep the ability through a change of controller until cleanup (CR 611.2c,
/// 514.2); it belongs to whoever controls the permanent (CR 113.8, 603.3a).
/// </summary>
[OwnCardRows("Uses each lent ability: the creature dies, attacks, taps or makes mana with it, at two and four seats.")]
[Trait("NotAGuard", "Plays the cards of the quoted-abilities release.")]
public sealed class QuotedForATurnInAGameTests
{
    public static TheoryData<string, string, int, string, bool, int, int> DeathReturns()
    {
        var data = new TheoryData<string, string, int, string, bool, int, int>();
        // card, price, power it adds, keyword, returns tapped, counters it returns with, life its caster gains.
        data.Add("Abnormal Endurance", "{1}{B}", 2, "", true, 0, 0);
        data.Add("Supernatural Stamina", "{B}", 2, "", true, 0, 0);
        data.Add("Demonic Gifts", "{1}{B}", 2, "", false, 0, 0);
        data.Add("Feign Death", "{B}", 0, "", true, 1, 0);
        data.Add("Undying Malice", "{B}", 0, "", true, 1, 0);
        data.Add("Fake Your Own Death", "{1}{B}", 2, "", true, 0, 0);
        data.Add("Pain 101", "{1}{B}", 0, "Deathtouch", true, 0, 0);
        data.Add("Infuse with Vitality", "{B}{G}", 0, "Deathtouch", true, 0, 2);
        data.Add("Return to Action", "{1}{B}", 1, "Lifelink", true, 0, 0);
        return data;
    }

    [Theory]
    [MemberData(nameof(DeathReturns))]
    public async Task TheDyingCreatureComesBackAsTheLentTriggerSays(string card, string price, int power, string keyword,
        bool tapped, int counters, int life)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var floor = TestGame.AtLeastSeats(seats);
            using var game = new TestGame();
            var (alice, bob) = (game.Alice, game.Bob);
            // Alice's card, Bob's creature: the trigger is Bob's, and it comes back under its owner's control.
            var bears = (Permanent)game.Place(alice, "Grizzly Bears");
            bears.ChangeController(bob);

            await Cast(game, alice, card, price, bears);

            Assert.Equal(2 + power, bears.GetEffectivePower());
            Assert.Equal(2, bears.GetEffectiveToughness());
            if (keyword.Length > 0) Assert.True(bears.HasEffectiveKeyword(keyword), keyword);
            var lent = Assert.Single(bears.Abilities.OfType<TriggeredAbility>());
            Assert.Same(bob, lent.Controller);
            Assert.Equal(20 + life, alice.LifeTotal);

            await Die(game, bears);

            // Fake Your Own Death: "you" is the dying creature's controller (CR 113.8), not the spell's.
            Assert.Equal((0, card == "Fake Your Own Death" ? 1 : 0), (Treasures(alice), Treasures(bob)));
            Assert.Contains(bears, alice.Zones.Battlefield.GetCards());
            Assert.DoesNotContain(bears, bob.Zones.Battlefield.GetCards());
            Assert.Equal(tapped, bears.IsTapped);
            Assert.Equal(counters, bears.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(2 + counters, bears.GetEffectivePower());
            if (keyword.Length > 0) Assert.False(bears.HasEffectiveKeyword(keyword), "it is a new object (CR 400.7)");
            Assert.Empty(bears.Abilities.OfType<TriggeredAbility>());

            await Die(game, bears);
            Assert.Contains(bears, alice.Zones.Graveyard.GetCards());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLentTriggerEndsAtCleanupAndNeedsADeath(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        var exiled = (Permanent)game.Place(alice, "Hill Giant");
        await Cast(game, alice, "Feign Death", "{B}", bears);
        await Cast(game, alice, "Feign Death", "{B}", exiled);

        // Exiled instead of dying, nothing triggers (CR 603.6c).
        game.Leave(exiled, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Contains(exiled, alice.Zones.Exile.GetCards());

        await game.PlayOnAsync(alice, 1, 1);
        Assert.Empty(bears.Abilities.OfType<TriggeredAbility>());
        await Die(game, bears);
        Assert.Contains(bears, alice.Zones.Graveyard.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoLentReturnsBringItBackOnceWithOneCounter(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        await Cast(game, alice, "Feign Death", "{B}", bears);
        await Cast(game, alice, "Feign Death", "{B}", bears);
        Assert.Equal(2, bears.Abilities.OfType<TriggeredAbility>().Count());

        await Die(game, bears);

        Assert.Contains(bears, alice.Zones.Battlefield.GetCards());
        Assert.Equal(1, bears.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCounterIsPartOfTheEntry(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        game.Place(alice, "Hardened Scales");
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        await Cast(game, alice, "Feign Death", "{B}", bears);

        await Die(game, bears);

        // CR 614.12: Hardened Scales, already there, adds its one to the counter the creature enters with.
        Assert.Equal(2, bears.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(bears.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VerdantRebirthReturnsItToTheOwnersHandAndDraws(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var drawn = game.Place(alice, "Forest", ZoneType.Library);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        bears.ChangeController(bob);

        await Cast(game, alice, "Verdant Rebirth", "{1}{G}", bears);
        Assert.Contains(drawn, alice.Zones.Hand.GetCards());

        await Die(game, bears);

        Assert.Contains(bears, alice.Zones.Hand.GetCards());
        Assert.DoesNotContain(bears, bob.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task TenaciousDeadComesBackOnlyWhenPaid(int seats, bool pays)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var dead = (Permanent)game.Place(alice, "Tenacious Dead");
        game.AddMana(alice, "{1}{B}");
        game.Script(alice).QueueYesNo(pays);

        await Die(game, dead);

        if (!pays)
        {
            Assert.Contains(dead, alice.Zones.Graveyard.GetCards());
            return;
        }

        Assert.Contains(dead, alice.Zones.Battlefield.GetCards());
        Assert.True(dead.IsTapped);
    }

    [Theory]
    [InlineData("Retraction Helix", 2)]
    [InlineData("Retraction Helix", 4)]
    [InlineData("Banishing Knack", 2)]
    [InlineData("Banishing Knack", 4)]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task TheBearersControllerTapsItToReturnAPermanent(string card, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(bob, "Grizzly Bears");
        bears.ClearSummoningSickness();
        var giant = (Permanent)game.Place(alice, "Hill Giant");
        giant.ChangeController(bob);
        var land = game.Place(alice, "Forest");

        await Cast(game, alice, card, "{U}", bears);

        var lent = Assert.Single(bears.Abilities.OfType<ActivatedAbility>());
        Assert.Same(bob, lent.Controller);
        // A nonland permanent: the land is no choice.
        Assert.False(await game.ActivateAsync(bob, lent, land));
        Assert.False(bears.IsTapped);
        Assert.True(await game.ActivateAsync(bob, lent, giant));
        await game.ResolveAsync();

        Assert.True(bears.IsTapped);
        Assert.Contains(giant, alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureThatJustArrivedCannotPayTheLentTap(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var bears = (Permanent)game.Enter(alice, "Grizzly Bears");
        var giant = game.Place(alice, "Hill Giant");
        await Cast(game, alice, "Retraction Helix", "{U}", bears);

        // CR 302.6.
        Assert.False(await game.ActivateAsync(alice, Assert.Single(bears.Abilities.OfType<ActivatedAbility>()), giant));
        Assert.Contains(giant, alice.Zones.Battlefield.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShovingMatchLendsTheTapToEveryCreatureThereAsItResolves(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var mine = Ready(game, alice, "Grizzly Bears");
        var theirs = Ready(game, bob, "Hill Giant");

        await Cast(game, alice, "Shoving Match", "{2}{U}");

        var late = Ready(game, alice, "Savannah Lions");
        Assert.Empty(late.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(bob, Assert.Single(theirs.Abilities.OfType<ActivatedAbility>()), mine));
        await game.ResolveAsync();
        Assert.True(mine.IsTapped);
        Assert.True(theirs.IsTapped);

        await game.PlayOnAsync(alice, 1, 1);
        Assert.Empty(theirs.Abilities.OfType<ActivatedAbility>());
    }

    [Theory]
    [InlineData("Brawl", "{3}{R}{R}", 2, true)]
    [InlineData("Brawl", "{3}{R}{R}", 4, true)]
    [InlineData("Gruesome Slaughter", "{6}", 2, false)]
    [InlineData("Gruesome Slaughter", "{6}", 4, false)]
    public async Task TheLentTapDealsTheBearersPower(string card, string price, int seats, bool everyCreature)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var colorless = Ready(game, alice, "Ornithopter");
        var bears = Ready(game, alice, "Grizzly Bears");
        var theirs = Ready(game, bob, "Memnite");
        var victim = Ready(game, bob, "Hill Giant");

        await Cast(game, alice, card, price);

        Assert.Equal(everyCreature ? 1 : 0, bears.Abilities.OfType<ActivatedAbility>().Count());
        Assert.Equal(everyCreature ? 1 : 0, theirs.Abilities.OfType<ActivatedAbility>().Count());
        // Ornithopter has power 0: only the grant matters, and its damage is its power as it resolves.
        var bearer = everyCreature ? bears : colorless;
        if (!everyCreature) bearer.Counters.Add(CounterType.PlusOnePlusOne);
        Assert.True(await game.ActivateAsync(alice, Assert.Single(bearer.Abilities.OfType<ActivatedAbility>()), victim));
        await game.ResolveAsync();

        Assert.Equal(everyCreature ? 2 : 1, victim.MarkedDamage);
        Assert.True(bearer.IsTapped);
    }

    [Theory]
    [InlineData("Lightning Volley", "{3}{R}", 2, false)]
    [InlineData("Lightning Volley", "{3}{R}", 4, false)]
    [InlineData("Flame Fusillade", "{3}{R}", 2, true)]
    [InlineData("Flame Fusillade", "{3}{R}", 4, true)]
    public async Task TheLentTapPingsAnyTarget(string card, string price, int seats, bool permanents)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        var land = (Permanent)game.Place(alice, "Forest");
        var theirs = Ready(game, bob, "Hill Giant");

        await Cast(game, alice, card, price);

        Assert.Empty(theirs.Abilities.OfType<ActivatedAbility>());
        Assert.Equal(permanents ? 1 : 0, land.Abilities.OfType<ActivatedAbility>().Count());
        var bearer = permanents ? land : bears;
        Assert.True(await game.ActivateAsync(alice, Assert.Single(bearer.Abilities.OfType<ActivatedAbility>()), bob));
        await game.ResolveAsync();

        Assert.Equal(19, bob.LifeTotal);
        Assert.True(bearer.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FurystokeGiantLendsItsTapToTheOtherCreatures(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        var theirs = Ready(game, bob, "Hill Giant");

        var furystoke = (Permanent)game.Enter(alice, "Furystoke Giant");
        await game.ResolveAsync();

        Assert.Empty(furystoke.Abilities.OfType<ActivatedAbility>());
        Assert.Empty(theirs.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(alice, Assert.Single(bears.Abilities.OfType<ActivatedAbility>()), bob));
        await game.ResolveAsync();
        Assert.Equal(18, bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PsychicTranceMakesWizardsCounterSpells(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var wizard = Ready(game, alice, "Fugitive Wizard");
        var bears = Ready(game, alice, "Grizzly Bears");
        await Cast(game, alice, "Psychic Trance", "{2}{U}{U}");
        Assert.Empty(bears.Abilities.OfType<ActivatedAbility>());

        var shock = game.Place(bob, "Shock", ZoneType.Hand);
        game.AddMana(bob, "{R}");
        Assert.True(await game.CastAsync(bob, shock, alice));
        var spell = game.Game.Services.Stack.Top!;
        Assert.True(await game.ActivateAsync(alice, Assert.Single(wizard.Abilities.OfType<ActivatedAbility>()), spell));
        await game.ResolveAsync();

        Assert.Equal(20, alice.LifeTotal);
        Assert.Contains(shock, bob.Zones.Graveyard.GetCards());
        Assert.True(wizard.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CommanderMustardsSoldiersHurtTheDefender(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var mustard = Ready(game, alice, "Commander Mustard");
        var soldier = Ready(game, alice, "Elite Vanguard");
        var bears = Ready(game, alice, "Grizzly Bears");
        game.AddMana(alice, "{2}{R}{W}");
        Assert.True(await game.ActivateAsync(alice, Assert.Single(mustard.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Empty(bears.Abilities.OfType<TriggeredAbility>());

        game.Script(alice).QueueAttackers(new CombatPlan([new(soldier, bob), new(bears, bob)]));
        await game.PlayOnAsync(alice, 1, 1);

        // 1 from the lent trigger, then 2 and 2 in combat.
        Assert.Equal(15, bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LoreholdApprenticesSpiritsHurtEachOpponent(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var apprentice = Ready(game, alice, "Lorehold Apprentice");
        var spirit = Ready(game, alice, "Wandering Ones");
        var shock = game.Place(alice, "Shock", ZoneType.Hand);
        game.AddMana(alice, "{R}");
        Assert.True(await game.CastAsync(alice, shock, apprentice));
        await game.ResolveAsync();

        Assert.True(await game.ActivateAsync(alice, Assert.Single(spirit.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.Equal(20, alice.LifeTotal);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(19, opponent.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GreaterStoneSpiritLendsToughnessAndFirebreathing(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var stone = Ready(game, alice, "Greater Stone Spirit");
        var bears = Ready(game, alice, "Grizzly Bears");
        game.AddMana(alice, "{2}{R}");
        Assert.True(await game.ActivateAsync(alice, Assert.Single(stone.Abilities.OfType<ActivatedAbility>()), bears));
        await game.ResolveAsync();
        Assert.Equal((2, 4), (bears.GetEffectivePower(), bears.GetEffectiveToughness()));

        game.AddMana(alice, "{R}");
        Assert.True(await game.ActivateAsync(alice, Assert.Single(bears.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal((3, 4), (bears.GetEffectivePower(), bears.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData("Run Wild", "{G}", "{G}", 2)]
    [InlineData("Run Wild", "{G}", "{G}", 4)]
    [InlineData("Resuscitate", "{1}{G}", "{1}", 2)]
    [InlineData("Resuscitate", "{1}{G}", "{1}", 4)]
    public async Task TheLentRegenerationSavesTheCreature(string card, string price, string cost, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var bears = Ready(game, alice, "Grizzly Bears");
        await Cast(game, alice, card, price, card == "Run Wild" ? [bears] : []);
        Assert.Equal(card == "Run Wild", bears.HasEffectiveKeyword("Trample"));

        game.AddMana(alice, cost);
        Assert.True(await game.ActivateAsync(alice, Assert.Single(bears.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        var blade = game.Place(alice, "Murder", ZoneType.Hand);
        game.AddMana(alice, "{1}{B}{B}");
        Assert.True(await game.CastAsync(alice, blade, bears));
        await game.ResolveAsync();

        Assert.Contains(bears, alice.Zones.Battlefield.GetCards());
        Assert.True(bears.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task HerdHeirloomAndDragonCursedHallsRewardAHit(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var drawn = game.Place(alice, "Forest", ZoneType.Library);
        var heirloom = (Permanent)game.Place(alice, "Herd Heirloom");
        var halls = (Permanent)game.Place(alice, "Dragon-Cursed Halls");
        var big = Ready(game, alice, "Craw Wurm");
        var bears = Ready(game, alice, "Grizzly Bears");
        var toBig = heirloom.Abilities.OfType<ActivatedAbility>().Single();
        Assert.False(await game.ActivateAsync(alice, toBig, bears), "power 4 or greater");
        Assert.True(await game.ActivateAsync(alice, toBig, big));
        await game.ResolveAsync();
        game.AddMana(alice, "{1}");
        Assert.True(await game.ActivateAsync(alice, halls.Abilities.OfType<ActivatedAbility>().Single(), bears));
        await game.ResolveAsync();
        Assert.True(big.HasEffectiveKeyword("Trample"));

        game.Script(alice).QueueAttackers(new CombatPlan([new(big, bob), new(bears, bob)]));
        await game.PlayOnAsync(alice, 1, 1);

        Assert.Contains(drawn, alice.Zones.Hand.GetCards());
        Assert.Single(alice.Zones.Battlefield.GetCards(), c => c.Name.StartsWith("Treasure", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HuntersProwessDrawsTheDamageAndWarriorsLessonDrawsForEach(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        for (var i = 0; i < 9; i++) game.Place(alice, "Forest", ZoneType.Library);
        var giant = Ready(game, alice, "Hill Giant");
        var bears = Ready(game, alice, "Grizzly Bears");
        await Cast(game, alice, "Hunter's Prowess", "{4}{G}", giant);
        game.Script(alice).QueueTargets([giant, bears]);
        await Cast(game, alice, "Warriors' Lesson", "{G}");
        Assert.Equal((6, 6), (giant.GetEffectivePower(), giant.GetEffectiveToughness()));
        Assert.True(giant.HasEffectiveKeyword("Trample"));

        game.Script(alice).QueueAttackers(new CombatPlan([new(giant, bob), new(bears, bob)]));
        await game.PlayOnAsync(alice, 1, 1);

        // Six for the Giant's damage, one for each of the two the Lesson chose: eight drawn, one left.
        Assert.Single(alice.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RootManipulationsAttackersGainLife(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        var lions = Ready(game, alice, "Savannah Lions");
        var theirs = Ready(game, bob, "Hill Giant");
        await Cast(game, alice, "Root Manipulation", "{3}{B}{G}");
        Assert.Equal((4, 4), (bears.GetEffectivePower(), bears.GetEffectiveToughness()));
        Assert.True(bears.HasEffectiveKeyword("Menace"));
        Assert.Empty(theirs.Abilities.OfType<TriggeredAbility>());

        game.Script(alice).QueueAttackers(new CombatPlan([new(bears, bob), new(lions, bob)]));
        await game.PlayOnAsync(alice, 1, 1);

        Assert.Equal(22, alice.LifeTotal);
        Assert.Equal(12, bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ShowstoppersDeadDealTwoToAnOpposingCreature(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        var lions = Ready(game, alice, "Savannah Lions");
        var theirs = Ready(game, bob, "Hill Giant");
        await Cast(game, alice, "Showstopper", "{1}{B}{R}");

        game.Script(alice).QueueTargets([theirs]);
        await Die(game, bears);

        Assert.Equal(2, theirs.MarkedDamage);
        Assert.Contains(lions, alice.Zones.Battlefield.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RainOfFilthLetsEachLandBeSacrificedForBlack(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var forest = (Permanent)game.Place(alice, "Forest");
        var theirs = (Permanent)game.Place(bob, "Forest");
        await Cast(game, alice, "Rain of Filth", "{B}");
        Assert.Single(theirs.Abilities.OfType<ManaAbility>());

        // Its own green mana is still there; the lent ability sacrifices it for black.
        var lent = forest.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.Black == 1);
        Assert.True(await game.ActAsync(alice, new PriorityAction.ActivateManaAbility(forest, lent)));

        Assert.Contains(forest, alice.Zones.Graveyard.GetCards());
        Assert.Equal(1, alice.ManaPool.Black);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DivergentGrowthPaysAGreenWhiteSpellFromForests(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var first = (Permanent)game.Place(alice, "Forest");
        var second = (Permanent)game.Place(alice, "Forest");
        var theirs = (Permanent)game.Place(bob, "Forest");
        await Cast(game, alice, "Divergent Growth", "{G}");
        Assert.Single(theirs.Abilities.OfType<ManaAbility>());

        var watchwolf = game.Place(alice, "Watchwolf", ZoneType.Hand);
        Assert.True(await game.CastAsync(alice, watchwolf));
        await game.ResolveAsync();

        Assert.Contains(watchwolf, alice.Zones.Battlefield.GetCards());
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
    }

    // Rain of Filth ruling of 2004-10-04: the lent ability sacrifices a tapped land too, and only the lands there as the
    // spell resolved have it (CR 611.2c).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RainOfFilthReachesTappedLandsAndNoLaterOne(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var forest = (Permanent)game.Place(alice, "Forest");
        forest.Tap();
        await Cast(game, alice, "Rain of Filth", "{B}");
        var later = (Permanent)game.Place(alice, "Island");
        Assert.Single(later.Abilities.OfType<ManaAbility>());

        var lent = forest.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated.Black == 1);
        Assert.True(await game.ActAsync(alice, new PriorityAction.ActivateManaAbility(forest, lent)));

        Assert.Contains(forest, alice.Zones.Graveyard.GetCards());
        Assert.Equal(1, alice.ManaPool.Black);
    }

    // Tenacious Dead ruling of 2013-07-01: its controller owns the trigger and pays; it returns under its owner's control.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABorrowedTenaciousDeadReturnsToItsOwner(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var dead = (Permanent)game.Place(bob, "Tenacious Dead");
        dead.ChangeController(alice);
        game.AddMana(alice, "{1}{B}");
        game.Script(alice).QueueYesNo(true);

        await Die(game, dead);

        Assert.Contains(dead, bob.Zones.Battlefield.GetCards());
        Assert.DoesNotContain(dead, alice.Zones.Battlefield.GetCards());
        Assert.True(dead.IsTapped);
        Assert.Equal(0, alice.ManaPool.Total);
    }

    // Fake Your Own Death ruling of 2022-04-29: a token's death still triggers; the Treasure is made, the token stays
    // gone (CR 111.7).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenStaysGoneButItsControllerGetsTheTreasure(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        await Cast(game, alice, "Raise the Alarm", "{1}{W}");
        var token = alice.Zones.Battlefield.GetCards().OfType<Permanent>().First(p => p.IsToken);
        await Cast(game, alice, "Fake Your Own Death", "{1}{B}", token);

        await Die(game, token);

        Assert.Single(alice.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsToken && p.IsEffectivelyCreature());
        Assert.Equal(1, Treasures(alice));
    }

    // CR 400.7: the card left the graveyard before the trigger resolved, so the trigger finds nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACardExiledInResponseStaysExiled(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        await Cast(game, alice, "Undying Malice", "{B}", bears);

        game.Leave(bears, ZoneType.Graveyard);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(bears, ZoneType.Graveyard, ZoneType.Exile, alice);
        await game.ResolveAsync();

        Assert.Contains(bears, alice.Zones.Exile.GetCards());
        Assert.Empty(alice.Zones.Battlefield.GetCards());
    }

    // Verdant Rebirth ruling of 2017-09-29: with its target gone the spell doesn't resolve, so no card is drawn.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VerdantRebirthDrawsNothingWithoutItsTarget(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        var drawn = game.Place(alice, "Forest", ZoneType.Library);
        var rebirth = game.Place(alice, "Verdant Rebirth", ZoneType.Hand);
        game.AddMana(alice, "{1}{G}");
        Assert.True(await game.CastAsync(alice, rebirth, bears));

        game.Leave(bears, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Contains(drawn, alice.Zones.Library.GetCards());
    }

    // Commander Mustard ruling of 2024-02-02: two activations are two instances, and both trigger.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoActivationsOfCommanderMustardAreTwoTriggers(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var mustard = Ready(game, alice, "Commander Mustard");
        var soldier = Ready(game, alice, "Elite Vanguard");
        for (var i = 0; i < 2; i++)
        {
            game.AddMana(alice, "{2}{R}{W}");
            Assert.True(await game.ActivateAsync(alice, mustard.Abilities.OfType<ActivatedAbility>().Single()));
            await game.ResolveAsync();
        }

        Assert.Equal(2, soldier.Abilities.OfType<TriggeredAbility>().Count());
        game.Script(alice).QueueAttackers(new CombatPlan([new(soldier, bob)]));
        await game.PlayOnAsync(alice, 1, 1);

        // Two power and two triggers of 1.
        Assert.Equal(16, bob.LifeTotal);
    }

    // CR 613.1f, 613.7: losing all abilities takes the one lent before it, and leaves one lent after it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LosingAllAbilitiesTakesOnlyWhatWasLentBefore(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var alice = game.Alice;
        var before = (Permanent)game.Place(alice, "Grizzly Bears");
        var after = (Permanent)game.Place(alice, "Hill Giant");

        await Cast(game, alice, "Feign Death", "{B}", before);
        await Cast(game, alice, "Eaten by Piranhas", "{1}{U}", before);
        await Cast(game, alice, "Eaten by Piranhas", "{1}{U}", after);
        await Cast(game, alice, "Feign Death", "{B}", after);

        Assert.Empty(before.Abilities.OfType<TriggeredAbility>());
        Assert.Single(after.Abilities.OfType<TriggeredAbility>());
        await Die(game, before);
        await Die(game, after);
        Assert.Contains(before, alice.Zones.Graveyard.GetCards());
        Assert.Contains(after, alice.Zones.Battlefield.GetCards());
    }

    // CR 702.26d, 613.1b, 514.2: the lent ability stays through phasing and a change of control, and goes at cleanup.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLentAbilityStaysThroughPhasingAndAChangeOfControl(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = Ready(game, alice, "Grizzly Bears");
        var giant = game.Place(alice, "Hill Giant");
        await Cast(game, alice, "Retraction Helix", "{U}", bears);

        using (game.Game.EnterScope())
        {
            bears.SetPhasedStatus(new(alice.Id));
            bears.SetPhasedStatus(null);
        }

        await Cast(game, bob, "Turn Against", "{4}{R}", bears);
        var lent = Assert.Single(bears.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(bob, lent, giant));
        // The ability on the stack is its new controller's (CR 113.8).
        Assert.Same(bob, game.Services.Stack.Top!.Controller);
        await game.ResolveAsync();
        Assert.Contains(giant, alice.Zones.Hand.GetCards());

        await game.PlayOnAsync(alice, 1, 1);
        Assert.Empty(bears.Abilities.OfType<ActivatedAbility>());
    }

    // CR 120.8: "that many" is the damage dealt, after prevention.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HuntersProwessDrawsOnlyWhatWasDealt(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        for (var i = 0; i < 7; i++) game.Place(alice, "Forest", ZoneType.Library);
        var giant = Ready(game, alice, "Hill Giant");
        await Cast(game, alice, "Hunter's Prowess", "{4}{G}", giant);
        var healer = Ready(game, bob, "Samite Healer");
        Assert.True(await game.ActivateAsync(bob, healer.Abilities.OfType<ActivatedAbility>().Single(), bob));
        await game.ResolveAsync();

        game.Script(alice).QueueAttackers(new CombatPlan([new(giant, bob)]));
        await game.PlayOnAsync(alice, 1, 1);

        // Six power, one prevented: five cards drawn of seven.
        Assert.Equal(15, bob.LifeTotal);
        Assert.Equal(2, alice.Zones.Library.GetCards().Count());
    }

    // CR 702.4b: two combat damage steps are two triggers.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DoubleStrikeDrawsTwice(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        for (var i = 0; i < 4; i++) game.Place(alice, "Forest", ZoneType.Library);
        var ace = Ready(game, alice, "Fencing Ace");
        game.Script(alice).QueueTargets([ace]);
        await Cast(game, alice, "Warriors' Lesson", "{G}");

        game.Script(alice).QueueAttackers(new CombatPlan([new(ace, bob)]));
        await game.PlayOnAsync(alice, 1, 1);

        Assert.Equal(2, alice.Zones.Library.GetCards().Count());
    }

    private static async Task Cast(TestGame game, Player caster, string card, string price, params object[] targets)
    {
        var spell = game.Place(caster, card, ZoneType.Hand);
        game.AddMana(caster, price);
        Assert.True(await game.CastAsync(caster, spell, targets), $"{card} is cast");
        await game.ResolveAsync();
    }

    private static int Treasures(Player player) =>
        player.Zones.Battlefield.GetCards().Count(c => c.Name.StartsWith("Treasure", StringComparison.Ordinal));

    private static async Task Die(TestGame game, Permanent creature)
    {
        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }
}
