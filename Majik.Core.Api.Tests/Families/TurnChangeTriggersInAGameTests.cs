using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Until-end-of-turn changes of power, toughness and keywords made by triggered abilities (CR 514.2, 608.2h,
/// 611.2c), and the two cards they finish.</summary>
public sealed class TurnChangeTriggersInAGameTests
{
    private const string Heritage = "Duelist's Heritage";
    private const string Targ = "Gnarling Targ";

    private static TestGame Table(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var game = new TestGame();
        // CR 704.5b: a turn draws a card.
        foreach (var player in game.Players)
            for (var i = 0; i < 5; i++) game.Place(player, "Forest", ZoneType.Library);
        return game;
    }

    private static Permanent Grunt(TestGame game, Player owner, params CardSubtype[] subtypes)
    {
        var grunt = TurnChangeWords.Put(game, owner, subtypes);
        grunt.ClearSummoningSickness();
        return grunt;
    }

    private static bool DoubleStrikes(Permanent creature) => CombatAbilities.HasDoubleStrike(creature);

    // "attacker" attacks: one creature at each of the other players, one each. "look" runs once the triggers resolved.
    private static async Task<Permanent[]> Attack(TestGame game, Player attacker, Player[] defenders, Player alice,
        Action<Permanent[]> look)
    {
        var creatures = defenders.Select(_ => Grunt(game, attacker)).ToArray();
        game.SetTurn(attacker);
        game.Script(attacker).QueueAttackers(new CombatPlan(
            [.. creatures.Select((creature, i) => new AttackerDeclaration(creature, defenders[i]))]));
        var looked = false;
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        game.Script(alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            look(creatures);
            looked = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(attacker);
        Assert.True(looked);
        return creatures;
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task DuelistsHeritage_AnotherPlayersAttack_LendsDoubleStrikeToTheChosenAttackerOrNothing(int seats, bool accepts)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        var bob = game.Bob;
        game.Place(alice, Heritage);
        var bystander = Grunt(game, alice);
        // At four seats Bob attacks the two players who are not Alice.
        var defenders = seats == 2 ? new[] { alice, alice } : new[] { game.Players[2], game.Players[3] };
        IReadOnlyList<object>? offered = null;
        game.Script(alice).OtherTargets = request =>
        {
            offered = [.. request.LegalCandidates];
            return [request.LegalCandidates[^1]];
        };
        game.Script(alice).QueueYesNo(accepts);
        var life = defenders[^1].LifeTotal;

        var attackers = await Attack(game, bob, defenders, alice, creatures =>
        {
            Assert.Equal([false, accepts], creatures.Select(DoubleStrikes));
            Assert.False(DoubleStrikes(bystander));
        });

        // CR 601.2c: exactly the attacking creatures were offered.
        Assert.Equal(attackers.Cast<object>().ToHashSet(), offered!.ToHashSet());
        // CR 702.4b, 514.2: two strikes in the turn, none after it.
        var lost = seats == 2 ? accepts ? 3 : 2 : accepts ? 2 : 1;
        Assert.Equal(life - lost, defenders[^1].LifeTotal);
        Assert.All(attackers, creature => Assert.False(DoubleStrikes(creature)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DuelistsHeritage_OwnAttack_LendsDoubleStrikeToItsOwnAttacker(int seats)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        game.Place(alice, Heritage);
        game.Script(alice).OtherTargets = request => [request.LegalCandidates[0]];
        game.Script(alice).QueueYesNo(true);
        var bob = game.Bob;
        var life = bob.LifeTotal;

        await Attack(game, alice, [bob], alice, creatures => Assert.True(DoubleStrikes(creatures[0])));

        Assert.Equal(life - 2, bob.LifeTotal);
    }

    // The simple agent, or the bot a player plays against.
    private static IPlayerAgent Bot(Player player, bool live) => live
        ? new BotPlayerAgent(player, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task DuelistsHeritage_ABot_HelpsNoAttackOnItself(int seats, bool live)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        game.Place(alice, Heritage);
        game.SetAgent(alice, Bot(alice, live));
        var bob = game.Bob;
        var life = alice.LifeTotal;
        game.SetTurn(bob);
        var attackers = new[] { Grunt(game, bob), Grunt(game, bob) };
        game.Script(bob).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, alice))]));

        await game.RunTurnAsync(bob);

        // The grunts deal 1 each, or are blocked by nobody: no second strike.
        Assert.Equal(life - 2, alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuelistsHeritage_ABotAtFourSeats_LendsItToTheAttackerOnTheBiggestThreat(bool live)
    {
        using var game = Table(4);
        var alice = game.Alice;
        var (bob, threat, other) = (game.Bob, game.Players[3], game.Players[2]);
        game.Place(alice, Heritage);
        game.SetAgent(alice, Bot(alice, live));
        // The biggest board is the biggest threat.
        for (var i = 0; i < 4; i++) Grunt(game, threat);
        var (threatLife, otherLife, aliceLife) = (threat.LifeTotal, other.LifeTotal, alice.LifeTotal);
        game.SetTurn(bob);
        var attackers = new[] { Grunt(game, bob), Grunt(game, bob), Grunt(game, bob) };
        game.Script(bob).QueueAttackers(new CombatPlan(
        [
            new AttackerDeclaration(attackers[0], alice), new AttackerDeclaration(attackers[1], other),
            new AttackerDeclaration(attackers[2], threat),
        ]));

        await game.RunTurnAsync(bob);

        Assert.Equal((threatLife - 2, otherLife - 1, aliceLife - 1), (threat.LifeTotal, other.LifeTotal, alice.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GnarlingTarg_KlingonsAndWarriorsGetPowerAndTrample_UntilEndOfTurn(int seats)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        var targ = game.Place(alice, Targ) as Permanent;
        var klingon = Grunt(game, alice, CardSubtype.Klingon);
        var warrior = Grunt(game, alice, CardSubtype.Warrior);
        var plain = Grunt(game, alice);
        var theirs = Grunt(game, game.Bob, CardSubtype.Warrior);
        Permanent? late = null;

        await Attack(game, alice, [game.Bob], alice, _ =>
        {
            // CR 611.2c: the set is fixed as the ability resolves.
            late = TurnChangeWords.Put(game, alice, CardSubtype.Warrior);
            foreach (var one in new[] { klingon, warrior })
            {
                Assert.Equal((3, 4), (one.GetEffectivePower(), one.GetEffectiveToughness()));
                Assert.True(CombatAbilities.HasKeyword(one, "Trample"));
            }
            foreach (var one in new[] { plain, theirs, late })
                Assert.Equal((1, 4), (one.GetEffectivePower(), one.GetEffectiveToughness()));
            Assert.Equal(4, targ!.GetEffectivePower());
        });

        Assert.All(new[] { klingon, warrior, late! }, one => Assert.Equal(1, one.GetEffectivePower()));
    }

    // Two resolutions add up; the source gone does not end them (CR 608.2h); they end at cleanup on another player's
    // turn too (CR 514.2).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OgreBattledriver_ThatCreature_AddsUp_OutlivesItsSource_AndEndsOnAnothersTurn(int seats)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        var first = (Permanent)game.Place(alice, "Ogre Battledriver");
        var second = (Permanent)game.Place(alice, "Ogre Battledriver");
        game.SetTurn(game.Bob);

        var entrant = game.Enter(alice, (Creature)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Recruit", "", 1, 4).Build(), alice));
        game.Leave(first, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(5, entrant.GetEffectivePower());
        Assert.True(CombatAbilities.HasKeyword(entrant, "Haste"));
        Assert.Equal(3, second.GetEffectivePower());

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(1, entrant.GetEffectivePower());
        Assert.False(CombatAbilities.HasKeyword(entrant, "Haste"));
    }

    // CR 400.7, 608.2h: "that creature" that left and came back is another object.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OgreBattledriver_ThatCreatureThatLeftAndCameBack_IsNotChanged(int seats)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        game.Place(alice, "Ogre Battledriver");
        var entrant = game.Enter(alice, (Creature)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Recruit", "", 1, 4).Build(), alice));
        game.Leave(entrant, ZoneType.Hand);
        game.MoveOntoBattlefield(alice, entrant);

        await game.ResolveAsync();

        // The second entry's own trigger, and nothing from the first.
        Assert.Equal(3, entrant.GetEffectivePower());
    }

    // CR 704.5f.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CausticCrawler_MinusOneMinusOne_KillsAOneToughnessCreature(int seats)
    {
        using var game = Table(seats);
        var alice = game.Alice;
        game.Place(alice, "Caustic Crawler");
        var victim = (Creature)game.Place(game.Bob, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Wisp", "", 1, 1).Build(), game.Bob));
        game.Script(alice).QueueTargets([victim]);
        game.Script(alice).QueueYesNo(true);
        game.Enter(alice, (Card)game.Game.CreateCard(alice, "Forest"));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }
}
