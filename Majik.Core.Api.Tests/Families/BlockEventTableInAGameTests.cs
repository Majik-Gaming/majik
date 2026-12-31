using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>How often, when and for whom an ability that watches blocks triggers (CR 509.3a-g).</summary>
[OwnCardRows("how often block abilities of different kinds fire beside each other in one combat")]
public sealed class BlockEventTableInAGameTests
{
    [Fact] // CR 509.3b, 509.3f: once for each flying attacker, asked as blockers are declared.
    public async Task SkystingerCountsTheFlyersItBlocksAsTheyWereDeclared()
    {
        using var game = Seats(2);
        var skystinger = (Permanent)game.Place(game.Bob, "Skystinger");
        var stand = (Permanent)game.Place(game.Bob, "Noble Stand");
        var attackers = new[] { "Storm Crow", "Storm Crow", "Grizzly Bears" }
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(skystinger, 2));
        await Declare(game, game.Alice, [.. attackers.Select(attacker => (attacker, (object)game.Bob))]);
        var fired = Firings(game);

        game.Game.Combat!.DeclareBlockers(attackers.Select(attacker => new BlockerDeclaration(skystinger, attacker)));
        // Neither a flyer that lands nor a bear that takes off after the declaration changes the count.
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(attackers[0], "Flying"));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(attackers[2], "Flying"));
        await Resolve(game);

        Assert.Equal(2, fired(skystinger));
        Assert.Equal(1, fired(stand));
        Assert.Equal(13, skystinger.GetEffectivePower());
        Assert.Equal(22, game.Bob.LifeTotal);
    }

    [Theory] // CR 509.3c-e
    [InlineData(1, 1, 1)]
    [InlineData(3, 1, 3)]
    public async Task AGroupAttackedOnceIsCountedOnceOrForEachBlocker(int blockers, int once, int each)
    {
        using var game = Seats(4);
        var warrior = (Permanent)game.Place(game.Alice, "Deeproot Warrior");
        var tiger = (Permanent)game.Place(game.Alice, "Cave Tiger");
        var inquisitors = (Permanent)game.Place(game.Alice, "Serra Inquisitors");
        await Declare(game, game.Alice, (warrior, game.Players[^1]), (tiger, game.Players[^1]), (inquisitors, game.Players[^1]));
        var fired = Firings(game);

        game.Game.Combat!.DeclareBlockers(new[] { warrior, tiger, inquisitors }.SelectMany(attacker =>
            Enumerable.Range(0, blockers).Select(_ => new BlockerDeclaration(Black(game, game.Players[^1]), attacker))));
        await Resolve(game);

        Assert.Equal((once, each, once), (fired(warrior), fired(tiger), fired(inquisitors)));
        Assert.Equal((3, 2 + each, 5), (warrior.GetEffectivePower(), tiger.GetEffectivePower(), inquisitors.GetEffectivePower()));
    }

    [Theory] // CR 509.3c-e, 509.4
    [InlineData("unblocked", 1, 1, 1)]
    [InlineData("beside a white one", 0, 1, 1)]
    [InlineData("beside a black one", 0, 1, 0)]
    [InlineData("after its blocker left", 0, 1, 1)]
    public async Task ABlackCreaturePutBlocking(string before, int once, int each, int black)
    {
        using var game = Seats(2);
        var warrior = (Permanent)game.Place(game.Alice, "Deeproot Warrior");
        var tiger = (Permanent)game.Place(game.Alice, "Cave Tiger");
        var inquisitors = (Permanent)game.Place(game.Alice, "Serra Inquisitors");
        var attackers = new[] { warrior, tiger, inquisitors };
        await Declare(game, game.Alice, [.. attackers.Select(attacker => (attacker, (object)game.Bob))]);
        var combat = game.Game.Combat!;
        var first = before == "unblocked" ? [] : attackers.Select(attacker => new BlockerDeclaration(
            before == "beside a black one" ? Black(game, game.Bob) : Bear(game, game.Bob), attacker)).ToArray();
        combat.DeclareBlockers(first);
        await Resolve(game);
        if (before == "after its blocker left")
            foreach (var pair in first) combat.RemoveFromCombat(pair.Blocker);
        var fired = Firings(game);

        var put = attackers.Select(attacker => (Attacker: attacker, Blocker: (Permanent)game.Place(game.Bob, "Escaped Null"))).ToArray();
        foreach (var (attacker, blocker) in put) EntersAttacking.Block(blocker, attacker);
        await Resolve(game);

        Assert.Equal((once, each, black), (fired(warrior), fired(tiger), fired(inquisitors)));
        Assert.All(put, pair => Assert.Equal(0, fired(pair.Blocker)));
    }

    [Fact] // CR 509.3g, 506.3d, 508.4
    public async Task AnAttackerThatWasPutAttackingIsUnblockedAndOneWhoseBlockerLeftIsNot()
    {
        using var game = Seats(4);
        var ships = Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(game.Alice, "Merchant Ship")).ToArray();
        game.Place(game.Alice, "Island");
        game.Place(game.Carol, "Island");
        var blocker = Bear(game, game.Carol);
        await Declare(game, game.Alice, (ships[0], game.Carol), (ships[1], game.Carol), (ships[4], game.Carol));
        var combat = game.Game.Combat!;
        combat.PutAttacking(ships[2], AttackTarget.Player(game.Carol));
        var fired = Firings(game);
        // Blocked before any blocker is declared, by a creature that is gone as they are.
        var early = Bear(game, game.Carol);
        EntersAttacking.Block(early, ships[4]);
        combat.RemoveFromCombat(early);

        combat.DeclareBlockers([new(blocker, ships[1])]);
        combat.RemoveFromCombat(blocker);
        combat.PutAttacking(ships[3], AttackTarget.Player(game.Carol));
        await Resolve(game);

        Assert.Equal([1, 0, 1, 0, 0], ships.Select(fired));
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    [Fact] // CR 608.2h: counted as it resolves. A creature that left combat is counted for nobody.
    public async Task ThePumpCountsTheBlockersThereAreAsItResolves()
    {
        using var game = Seats(2);
        var elk = (Permanent)game.Place(game.Alice, "Gang of Elk");
        var gone = (Permanent)game.Place(game.Alice, "Rabid Elephant");
        await Declare(game, game.Alice, (elk, game.Bob), (gone, game.Bob));
        var combat = game.Game.Combat!;
        combat.DeclareBlockers([new(Bear(game, game.Bob), elk), new(Bear(game, game.Bob), gone)]);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using var scope = game.Game.EnterScope();
        EntersAttacking.Block(Bear(game, game.Bob), elk);
        combat.RemoveFromCombat(gone);
        await game.ResolveAsync();

        Assert.Equal((9, 8), (elk.GetEffectivePower(), elk.GetEffectiveToughness()));
        Assert.Equal((3, 4), (gone.GetEffectivePower(), gone.GetEffectiveToughness()));
    }

    [Theory] // CR 400.7, 608.2h: the other creature is one object, its controller the last one it had.
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheOtherCreatureIsTheOneThatBlocked(int seats)
    {
        using var game = Seats(seats);
        var foe = game.Players[^1];
        var drake = (Permanent)game.Place(game.Alice, "Flailing Drake");
        var rager = (Permanent)game.Place(game.Alice, "Vicious Battlerager");
        var stays = (Permanent)game.Place(foe, "Storm Crow");
        var returns = (Permanent)game.Place(foe, "Storm Crow");
        var dies = Bear(game, foe);
        var stolen = Bear(game, foe);
        await Declare(game, game.Alice, (drake, foe), (rager, foe));
        game.Game.Combat!.DeclareBlockers([new(stays, drake), new(returns, drake), new(dies, rager), new(stolen, rager)]);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        game.Leave(returns, ZoneType.Exile);
        game.Place(foe, returns);
        game.Leave(dies, ZoneType.Graveyard);
        stolen.ChangeController(game.Alice);
        await game.ResolveAsync();

        Assert.Equal((2, 3), (stays.GetEffectivePower(), stays.GetEffectiveToughness()));
        Assert.Equal((1, 2), (returns.GetEffectivePower(), returns.GetEffectiveToughness()));
        Assert.Equal((2, 3), (drake.GetEffectivePower(), drake.GetEffectiveToughness()));
        Assert.Equal(15, foe.LifeTotal);
        Assert.Equal(15, game.Alice.LifeTotal);
    }

    [Fact] // CR 508.5, 508.5a: the player this creature attacks, also through a planeswalker and after it was moved.
    public async Task TheDefendingPlayerIsTheOneThisCreatureAttacks()
    {
        using var game = Seats(4);
        var fogs = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Alice, "Flint Golem")).ToArray();
        var walker = game.Place(game.Carol, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), game.Carol));
        var library = game.Players.ToDictionary(player => player, player => player.Zones.Library.CardsView.Count);
        await Declare(game, game.Alice, (fogs[0], game.Bob), (fogs[1], walker), (fogs[2], game.Bob));
        var combat = game.Game.Combat!;
        combat.DeclareBlockers([new(Bear(game, game.Bob), fogs[0]), new(Bear(game, game.Carol), fogs[1]), new(Bear(game, game.Bob), fogs[2])]);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        Assert.True(combat.Reselect(fogs[2].Ref, AttackTarget.Player(game.Players[^1])));
        await game.ResolveAsync();

        Assert.Equal([0, 3, 3, 3], game.Players.Select(player => library[player] - player.Zones.Library.CardsView.Count));
    }

    [Theory] // CR 702.73a, 509.3f
    [InlineData("Spined Sliver", 1, 1)]
    [InlineData("Berserk Murlodont", 1, 1)]
    [InlineData("Tattered Ratter", 2, 0)]
    public async Task ACreatureOfEveryTypeIsOneOfThem(string watcher, int power, int toughness)
    {
        using var game = Seats(2);
        game.Place(game.Alice, watcher);
        var changeling = new WatchedCreatureFixtures.Creature(2, 2, Keyword: "Changeling").Place(game, game.Alice);
        var bear = Bear(game, game.Alice);
        await Declare(game, game.Alice, (changeling, game.Bob), (bear, game.Bob));
        game.Game.Combat!.DeclareBlockers([new(Bear(game, game.Bob), changeling), new(Bear(game, game.Bob), bear)]);
        await Resolve(game);

        Assert.Equal((2 + power, 2 + toughness), (changeling.GetEffectivePower(), changeling.GetEffectiveToughness()));
        Assert.Equal((2, 2), (bear.GetEffectivePower(), bear.GetEffectiveToughness()));
    }

    [Theory] // CR 702.26b, 603.3a, 707.2: what a phased-out, a stolen and a copied game still listens to.
    [InlineData("as it is", 1, 0)]
    [InlineData("phased out", 0, 0)]
    [InlineData("stolen", 0, 1)]
    public async Task ACopyOfTheGameHearsTheSameBlocks(string change, int alice, int carol)
    {
        using var game = Seats(4);
        var stand = (Permanent)game.Place(game.Alice, "Noble Stand");
        var quarters = Bear(game, game.Alice);
        var other = Bear(game, game.Carol);
        var attackers = new[] { Bear(game, game.Bob), Bear(game, game.Bob) };
        await Declare(game, game.Bob, (attackers[0], game.Alice), (attackers[1], game.Carol));
        if (change == "phased out") { using var phasing = game.Game.EnterScope(); PhaseGroups.Apply([stand], []); }
        if (change == "stolen") stand.ChangeController(game.Carol);

        foreach (var players in new[] { GameStateCloner.Clone(game.Players).Players, game.Players })
        {
            var copy = players[0].Game!;
            Permanent In(Permanent card) => players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
                .Single(found => found.InstanceId == card.InstanceId);
            var life = players.Select(player => player.LifeTotal).ToArray();
            using var scope = copy.EnterScope();
            copy.Combat!.DeclareBlockers([new(In(quarters), In(attackers[0])), new(In(other), In(attackers[1]))]);
            Assert.Equal(alice + carol, copy.Services.Triggers.PendingCount);
            if (copy != game.Game) continue;
            await Resolve(game);
            Assert.Equal([life[0] + 2 * alice, life[1], life[2] + 2 * carol, life[3]], players.Select(player => player.LifeTotal));
        }
    }

    [Theory] // CR 800.4a: the ability of a player who left is gone; that of a player who stays costs the others.
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerLeavesBeforeItResolves(bool watcherLeaves)
    {
        using var game = Seats(4);
        game.Place(game.Carol, "Heat of Battle");
        var attacker = Bear(game, game.Alice);
        var blocker = Bear(game, game.Bob);
        await Declare(game, game.Alice, (attacker, game.Bob));
        game.Game.Combat!.DeclareBlockers([new(blocker, attacker)]);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        using (game.Game.EnterScope())
        {
            var left = game.Game.ConcedeWhenNextChecked(watcherLeaves ? game.Carol : game.Bob);
            await game.Game.SettleConcessionsAsync();
            Assert.True(left.IsCompletedSuccessfully);
        }
        await game.ResolveAsync();

        Assert.Equal(20, (watcherLeaves ? game.Bob : game.Carol).LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact] // CR 508.3a, 509.3a: one damage for the attack, one for the block, for every creature that is in either.
    public async Task TheMinefieldHitsEachCombatantOnce()
    {
        using var game = Seats(2);
        var field = (Permanent)game.Place(game.Alice, "Powerstone Minefield");
        var attackers = new[] { new WatchedCreatureFixtures.Creature(1, 9).Place(game, game.Alice), new WatchedCreatureFixtures.Creature(1, 9).Place(game, game.Alice) };
        var blocker = new WatchedCreatureFixtures.Creature(1, 9).Place(game, game.Bob);
        game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(blocker, 1));
        var fired = Firings(game);
        await Declare(game, game.Alice, (attackers[0], game.Bob), (attackers[1], game.Bob));
        await game.ResolveAsync();
        Assert.Equal(2, fired(field));
        game.Game.Combat!.DeclareBlockers(attackers.Select(attacker => new BlockerDeclaration(blocker, attacker)));
        await Resolve(game);

        Assert.Equal(3, fired(field));
        Assert.All([.. attackers, blocker], creature => Assert.Equal(2, creature.MarkedDamage));
    }

    private static Permanent Black(TestGame game, Player owner) => new WatchedCreatureFixtures.Creature(1, 1, Mana: "{B}").Place(game, owner);

    private static async Task Resolve(TestGame game)
    {
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        await game.ResolveAsync();
    }

    /// <summary>The older "attacks or blocks" of a creature itself, an ability that watches every block, and token copies of
    /// both kinds of creature: each fires once in the same declaration.</summary>
    [Fact]
    public async Task OlderAbilitiesAndCopiesFireOnceBesideTheOthers()
    {
        using var game = Seats(2);
        var captain = (Permanent)game.Place(game.Alice, "Hamlet Captain");
        var infantry = (Permanent)game.Place(game.Alice, "Goblin Elite Infantry");
        var captainCopy = await DeckCardBehaviour.BuildContextAurasInAGameTests.CopyToken(game, captain);
        var infantryCopy = await DeckCardBehaviour.BuildContextAurasInAGameTests.CopyToken(game, infantry);
        var strain = (Permanent)game.Place(game.Alice, "Battle Strain");
        Permanent[] blockers = [captain, infantry, captainCopy, infantryCopy];
        var attackers = blockers.Select(_ => Bear(game, game.Bob)).ToArray();
        var fired = Firings(game);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([.. attackers.Select(attacker => new AttackerDeclaration(attacker, game.Alice))]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([.. blockers.Zip(attackers, (blocker, attacker) => new BlockerDeclaration(blocker, attacker))]));
        game.Place(game.Bob, "Mountain", ZoneType.Library);

        await game.RunTurnAsync(game.Bob);

        Assert.Equal([1, 1, 1, 1], blockers.Select(fired));
        Assert.Equal(4, fired(strain));
    }

    /// <summary>"Attacks or blocks" listens to every event of the game, and one that is no attack or block costs it nothing.</summary>
    [Fact]
    public void AMinefieldAllocatesNothingForOtherEvents()
    {
        using var game = Seats(2);
        var creature = Bear(game, game.Alice);
        var tapped = new PermanentTappedEvent(creature);
        void Publish() => game.Services.Triggers.EvaluateTriggers(tapped);
        Publish();
        var without = AllocationMeasurement.MeasureBytes(Publish).RequireClean();
        game.Place(game.Bob, "Powerstone Minefield");
        Publish();

        AllocationMeasurement.MeasureBytes(Publish).AtMost(without);
    }

    private static Func<Permanent, int> Firings(TestGame game)
    {
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        return source => fired.Count(entry => entry.Ability.Source == source);
    }
}
