using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Which declarations complete a printed count, and whose ability it is (CR 109.5, 506.5, 508.3, 508.4, 611.2c).</summary>
public sealed class DeclaredAttackRulesInAGameTests
{
    [Theory]
    [InlineData("Horn of the Mark")]
    [InlineData("Landroval, Horizon Witness")]
    public async Task EachAttackedPlayerNeedsTwoOfTheAttackersForItself(string name)
    {
        using var split = Seats(4);
        var source = (Permanent)split.Place(split.Alice, name);
        var walker = (Permanent)split.Place(split.Bob, DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 9).Build(), split.Bob));
        await Declare(split, split.Alice, (Bear(split, split.Alice), split.Bob), (Bear(split, split.Alice), walker),
            (Bear(split, split.Alice), split.Carol));
        Assert.Equal(0, Firings(split, source));

        using var pairs = Seats(4);
        source = (Permanent)pairs.Place(pairs.Alice, name);
        var attackers = Enumerable.Range(0, 5).Select(_ => Bear(pairs, pairs.Alice)).ToArray();
        pairs.Script(pairs.Alice).OtherTargets = request => [request.LegalCandidates[0]];
        await Declare(pairs, pairs.Alice, (attackers[0], pairs.Bob), (attackers[1], pairs.Bob), (attackers[2], pairs.Carol),
            (attackers[3], pairs.Carol), (attackers[4], pairs.Players[3]));
        Assert.Equal(2, Firings(pairs, source));
    }

    [Theory]
    [InlineData("alone", 0)]
    [InlineData("with a creature that isn't legendary", 0)]
    [InlineData("while the other legendary creature stays home", 0)]
    [InlineData("with a legendary creature at another player", 1)]
    public async Task MerryNeedsAnotherLegendaryAttacker(string attack, int draws)
    {
        using var game = Seats(4);
        var you = game.Alice;
        var merry = (Permanent)game.Place(you, "Merry, Esquire of Rohan");
        var legend = new WatchedCreatureFixtures.Creature(Legendary: true).Place(game, you);
        var bear = Bear(game, you);
        var hand = you.Zones.Hand.Count;
        await Declare(game, you, attack switch
        {
            "alone" => [(merry, game.Bob)],
            "with a legendary creature at another player" => [(merry, game.Bob), (legend, game.Carol)],
            _ => [(merry, game.Bob), (bear, game.Bob)],
        });
        await game.ResolveAsync();
        Assert.Equal(hand + draws, you.Zones.Hand.Count);
    }

    [Fact]
    public async Task TwoTacticiansAreEachOthersWarrior()
    {
        using var game = Seats(2);
        var pair = new[] { (Permanent)game.Place(game.Alice, "Paired Tactician"), (Permanent)game.Place(game.Alice, "Paired Tactician") };
        await Declare(game, game.Alice, (pair[0], game.Bob), (pair[1], game.Bob));
        await game.ResolveAsync();
        Assert.All(pair, tactician => Assert.Equal(1, tactician.Counters.Count(CounterType.PlusOnePlusOne)));
    }

    [Fact]
    public async Task BattalionCountsTheWholeDeclarationWhateverIsAttacked()
    {
        using var game = Seats(2);
        var you = game.Alice;
        var elite = (Permanent)game.Place(you, "Boros Elite");
        var kavu = (Permanent)game.Place(you, "Rogue Kavu");
        var walker = (Permanent)game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 9).Build(), game.Bob));
        await Declare(game, you, (elite, walker), (kavu, game.Bob), (Bear(game, you), game.Bob));
        Assert.Equal((1, 0), (Firings(game, elite), Firings(game, kavu)));
    }

    [Fact]
    public async Task ACreaturePutInAttackingDoesNotSpoilALoneAttack()
    {
        using var game = Seats(2);
        var you = game.Alice;
        var kavu = (Permanent)game.Place(you, "Rogue Kavu");
        var late = new WatchedCreatureFixtures.Creature(Token: true).Place(game, you);
        await Declare(game, you, (kavu, game.Bob));
        game.Game.Combat!.PutAttacking(late, AttackTarget.Player(game.Bob));
        await game.ResolveAsync();
        Assert.Equal(3, kavu.GetEffectivePower());
    }

    [Fact]
    public async Task ACreaturePutInAttackingByItselfWasNotDeclared()
    {
        using var game = Seats(2);
        var you = game.Alice;
        var kavu = (Permanent)game.Place(you, "Rogue Kavu");
        using (game.Game.EnterScope()) game.Game.BeginCombat(you).PutAttacking(kavu, AttackTarget.Player(game.Bob));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.True(kavu.IsAttacking());
        Assert.Equal(0, Firings(game, kavu));
    }

    [Theory]
    [InlineData("Whenever you attack with exactly two creatures", true)]
    [InlineData("Whenever two or more creatures your opponents control attack", false)]
    public async Task TheCountBelongsToThePrintedSide(string head, bool yours)
    {
        foreach (var byYou in new[] { true, false })
        {
            using var game = Seats(4);
            var source = new WatchedCreatureFixtures.Creature().Place(game, game.Carol, TriggerProductGame.Frame(head, "draw a card"));
            source.ChangeController(game.Alice);
            var actor = byYou ? game.Alice : game.Bob;
            await Declare(game, actor, (Bear(game, actor), game.Carol), (Bear(game, actor), game.Players[3]));
            Assert.Equal(byYou == yours ? 1 : 0, Firings(game, source));
        }
    }

    [Fact]
    public async Task RossChangesTheCreaturesAttackingAsItResolves()
    {
        using var game = Seats(2);
        var you = game.Alice;
        var ross = (Permanent)game.Place(you, "General Thunderbolt Ross");
        var (stays, leaves) = (Bear(game, you), Bear(game, you));
        var late = new WatchedCreatureFixtures.Creature(Token: true).Place(game, you);
        var later = new WatchedCreatureFixtures.Creature(Token: true).Place(game, you);
        await Declare(game, you, (ross, game.Bob), (stays, game.Bob), (leaves, game.Bob));
        game.Game.Combat!.RemoveFromCombat(leaves);
        game.Game.Combat!.PutAttacking(late, AttackTarget.Player(game.Bob));
        await game.ResolveAsync();
        game.Game.Combat!.PutAttacking(later, AttackTarget.Player(game.Bob));
        game.Game.Combat!.RemoveFromCombat(stays);
        Assert.Equal((2, 3, 2, 3, 2), (ross.GetEffectivePower(), stays.GetEffectivePower(), leaves.GetEffectivePower(),
            late.GetEffectivePower(), later.GetEffectivePower()));
    }

    [Theory]
    [InlineData("your stolen commander", 1)]
    [InlineData("an opponent's commander", 0)]
    public async Task IronsoulAsksWhoControlsTheCommander(string commander, int firings)
    {
        using var game = Seats(4);
        var ironsoul = (Permanent)game.Place(game.Alice, "Ironsoul Enforcer");
        var artifact = game.Place(game.Alice, "Sol Ring", ZoneType.Graveyard);
        var theirs = new WatchedCreatureFixtures.Creature(Commander: true).Place(game, game.Bob);
        var actor = game.Bob;
        if (commander == "your stolen commander") theirs.ChangeController(actor = game.Alice);
        game.Script(game.Alice).OtherTargets = _ => [artifact];
        await Declare(game, actor, (theirs, game.Carol));
        Assert.Equal(firings, Firings(game, ironsoul));
        await game.ResolveAsync();
        Assert.Equal(firings == 1 ? ZoneType.Battlefield : ZoneType.Graveyard, artifact.Zone);
    }

    [Fact]
    public async Task AGrantedLoneAttackBelongsToTheCreaturesController()
    {
        using var game = Seats(4);
        var you = game.Alice;
        var attacker = Bear(game, you);
        ((Permanent)game.Place(game.Bob, "Idolized")).AttachAura(attacker);
        ((Permanent)game.Place(game.Bob, "Voltaic Whip")).AttachTo(attacker);
        game.Place(game.Bob, "Sol Ring");
        game.Place(you, "Forest");
        var (hand, life, otherHand, otherLife) = (you.Zones.Hand.Count, you.LifeTotal, game.Bob.Zones.Hand.Count, game.Bob.LifeTotal);
        await Declare(game, you, (attacker, game.Carol));
        Assert.Equal(2, Firings(game, attacker));
        // X is counted as the ability resolves (CR 608.2h): the attacker and these two.
        Bear(game, you);
        game.Place(you, "Sol Ring");
        await game.ResolveAsync();
        Assert.Equal((hand + 1, life - 1), (you.Zones.Hand.Count, you.LifeTotal));
        Assert.Equal((otherHand, otherLife), (game.Bob.Zones.Hand.Count, game.Bob.LifeTotal));
        Assert.Equal((2 + 2 + 3, 2 + 3), (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FiremaneGainsLifeOnlyWithALegalTarget(bool targetLeaves)
    {
        using var game = Seats(4);
        var you = game.Alice;
        var avenger = (Permanent)game.Place(you, "Firemane Avenger");
        var target = new WatchedCreatureFixtures.Creature(Toughness: 5).Place(game, game.Carol);
        game.Script(you).OtherTargets = _ => [target];
        await Declare(game, you, (avenger, game.Bob), (Bear(game, you), game.Bob), (Bear(game, you), game.Carol));
        if (targetLeaves) game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(targetLeaves ? 20 : 23, you.LifeTotal);
        Assert.Equal(targetLeaves ? 0 : 3, target.MarkedDamage);
    }

    [Fact]
    public async Task ACopyAndAStolenSourceKeepTheirOwnControllers()
    {
        using var game = Seats(4);
        var you = game.Alice;
        var corps = (Permanent)game.Place(you, "Bomber Corps");
        game.Script(you).OtherTargets = _ => [game.Bob];
        await Declare(game, you, (corps, game.Bob), (Bear(game, you), game.Bob), (Bear(game, you), game.Carol));
        var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
            entry => entry.Object is TriggeredAbility firing && firing.Source == corps);
        using (game.Game.EnterScope())
        {
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Carol, game.Services.EventBus);
            Assert.Same(game.Carol, copy.Controller);
            corps.ChangeController(game.Carol);
        }
        game.Leave(corps, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ABattalionOfAStolenSourceIsItsNewControllers()
    {
        using var game = Seats(4);
        var elite = (Permanent)game.Place(game.Bob, "Boros Elite");
        elite.ChangeController(game.Alice);
        var companions = new[] { Bear(game, game.Alice), Bear(game, game.Alice) };
        await Declare(game, game.Alice, (elite, game.Bob), (companions[0], game.Carol), (companions[1], game.Bob));
        Assert.Same(game.Alice, Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>()).Controller);
        var fork = PutCountersCostInAGameTests.Fork(game.Game);
        Assert.True(fork.State.IsComplete);
        var copied = (Permanent)fork.State.CardMap[elite.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal((3, 1), (copied.GetEffectivePower(), elite.GetEffectivePower()));
        // Who still attacks as it resolves doesn't matter.
        foreach (var companion in companions) game.Leave(companion, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(3, elite.GetEffectivePower());
    }

    [Theory]
    [InlineData("Whenever you attack with exactly two creatures")]
    [InlineData("Whenever you attack with two or more creatures")]
    [InlineData("Whenever a player attacks with two or more creatures")]
    public async Task APaidInstructionStillNamesTheCountedAttackers(string head)
    {
        using var game = Seats(2);
        var you = game.Alice;
        new WatchedCreatureFixtures.Creature().Place(game, you, TriggerProductGame.Frame(head,
            "you may pay {1}. If you do, those creatures get +1/+1 until end of turn"));
        game.AddMana(you, "C");
        game.Script(you).QueueYesNo(true);
        var pair = new[] { Bear(game, you), Bear(game, you) };
        var home = Bear(game, you);
        await Declare(game, you, (pair[0], game.Bob), (pair[1], game.Bob));
        await game.ResolveAsync();
        Assert.All(pair, creature => Assert.Equal(3, creature.GetEffectivePower()));
        Assert.Equal(2, home.GetEffectivePower());
    }

    [Theory]
    [InlineData("alone at a player", 1, 6)]
    [InlineData("alone at a planeswalker", 1, 6)]
    [InlineData("with another creature", 0, 5)]
    public async Task NefaroxMakesOnlyTheDefendingPlayerSacrifice(string attack, int sacrificed, int power)
    {
        using var game = Seats(4);
        var you = game.Alice;
        var nefarox = (Permanent)game.Place(you, "Nefarox, Overlord of Grixis");
        var companion = Bear(game, you);
        var walker = (Permanent)game.Place(game.Carol, DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 9).Build(), game.Carol));
        foreach (var opponent in game.Players.Skip(1))
            for (var i = 0; i < 2; i++) Bear(game, opponent);
        await Declare(game, you, attack switch
        {
            "alone at a player" => [(nefarox, game.Carol)],
            "alone at a planeswalker" => [(nefarox, walker)],
            _ => [(nefarox, game.Carol), (companion, game.Bob)],
        });
        await game.ResolveAsync();
        Assert.Equal(power, nefarox.GetEffectivePower());
        Assert.Equal([2, 2, 2 - sacrificed, 2], game.Players.Select(player =>
            player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsEffectivelyCreature())));
        Assert.Contains(walker, game.Carol.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task ExactlyTwoCountsOnlyYourOwnAttack(bool yours, int firings)
    {
        using var game = Seats(4);
        var source = new WatchedCreatureFixtures.Creature().Place(game, game.Alice,
            TriggerProductGame.Frame("Whenever you attack with exactly two creatures", "draw a card"));
        var attacker = yours ? game.Alice : game.Bob;
        await Declare(game, attacker, (Bear(game, attacker), game.Carol), (Bear(game, attacker), game.Carol));
        Assert.Equal(firings, Firings(game, source));
    }

    private static int Firings(TestGame game, Permanent source) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(firing => firing.Source == source);
}
