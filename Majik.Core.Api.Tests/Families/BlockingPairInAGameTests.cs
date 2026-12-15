using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 509.1b — a restriction between one attacker and one blocker, as one data rule, in real games: what the judge
/// refuses, what a declaration prompt offers, and how long each rule lasts. A restriction is checked only as blockers
/// are declared (CR 509.1h, 506.4): a creature already blocking stays blocking.
/// </summary>
[Trait("Category", "Guard")]
[CatalogOwner(typeof(BlockingPairFamily))]
[PlaysFamily(BlockingPairFamily.FamilyName)]
public sealed class BlockingPairInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static BlockPlan Block(Permanent attacker, params Permanent[] blockers) =>
        new([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]);

    /// <summary>The declaration judge's answer for one pair: accepted, as the player's prompt would take it.</summary>
    internal static bool Accepts(TestGame game, Permanent attacker, Permanent blocker) =>
        BlockingRestrictionInAGameTests.Request(game, blocker.Controller!, attacker).Check(Block(attacker, blocker)) is null;

    /// <summary>The offer's answer for the same pair: the blocker lists the attacker among those it may block.</summary>
    internal static bool Offers(TestGame game, Permanent attacker, Permanent blocker) =>
        CombatDeclarationRules.LegalBlocks([attacker], [blocker], game.Services.Effects)
            .TryGetValue(blocker, out var offered) && offered.Contains(attacker);

    /// <summary>Both answers, which must agree (the offer and the judge are one rule).</summary>
    internal static bool Allowed(TestGame game, Permanent attacker, Permanent blocker)
    {
        var judged = Accepts(game, attacker, blocker);
        Assert.Equal(judged, Offers(game, attacker, blocker));
        return judged;
    }

    // CR 509.1b: Questing Beast and Cynical Loner were built without their restriction (the factory overload no deck called).
    [Fact]
    public void ADeckBuiltQuestingBeastCannotBeBlockedByPowerTwoOrLess()
    {
        using var game = new TestGame();
        var beast = Put(game, game.Alice, "Questing Beast");
        Assert.False(Allowed(game, beast, Put(game, game.Bob, "Grizzly Bears")));
        Assert.True(Allowed(game, beast, Put(game, game.Bob, "Hill Giant")));
    }

    [Fact]
    public void ADeckBuiltCynicalLonerCannotBeBlockedByGlimmers()
    {
        using var game = new TestGame();
        var loner = Put(game, game.Alice, "Cynical Loner");
        Assert.False(Allowed(game, loner, Put(game, game.Bob, "Enduring Courage")));
        Assert.True(Allowed(game, loner, Put(game, game.Bob, "Grizzly Bears")));
    }

    // CR 509.1b, one card of each printed shape, with a creature the rule matches and one it does not.
    [Theory]
    [InlineData("Steel Leaf Champion", "Grizzly Bears", "Hill Giant")]
    [InlineData("Brushfire Elemental", "Grizzly Bears", "Hill Giant")]
    [InlineData("Juggernaut", "Wall of Stone", "Hill Giant")]
    [InlineData("Stromkirk Noble", "Elite Vanguard", "Grizzly Bears")]
    [InlineData("Silhana Ledgewalker", "Grizzly Bears", "Serra Angel")]
    [InlineData("Amrou Kithkin", "Hill Giant", "Grizzly Bears")]
    public void EachPrintedFilterRefusesWhatItMatchesAndOnlyThat(string attackerName, string forbidden, string allowed)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, attackerName);
        Assert.False(Allowed(game, attacker, Put(game, game.Bob, forbidden)));
        Assert.True(Allowed(game, attacker, Put(game, game.Bob, allowed)));
    }

    // CR 509.1b: "can't block [creatures]" is on the blocker, and it reads the attacker.
    [Fact]
    public void ACreatureThatCannotBlockCreaturesWithPowerTwoOrGreaterReadsTheAttacker()
    {
        using var game = new TestGame();
        var orcs = Put(game, game.Bob, "Ironclaw Orcs");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var memnite = Put(game, game.Alice, "Memnite");
        Assert.False(Allowed(game, bears, orcs));
        Assert.True(Allowed(game, memnite, orcs));
        // CR 613.4: an attacker pumped to power 2 is no longer one the creature may block, and the other way round.
        var pump = PtEffects.PumpUntilEndOfTurn(memnite, 1, 1);
        game.Services.Effects.Register(pump);
        Assert.False(Allowed(game, memnite, orcs));
        game.Services.Effects.Unregister(pump);
        Assert.True(Allowed(game, memnite, orcs));
    }

    // CR 509.1b, 613.4: the blocker's power as it is when blockers are declared.
    [Fact]
    public void ThePowerOfTheBlockerIsReadWhenBlockersAreDeclared()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bears, 1, 1));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(giant, -1, -1));
        Assert.True(Allowed(game, steel, bears));
        Assert.False(Allowed(game, steel, giant));
    }

    // CR 508.1, 509.1b: two restrictions on one attacker both apply; flying and menace still apply beside them.
    [Fact]
    public void RestrictionsIntersectWithEachOtherAndWithTheOtherRulesOfBlocking()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var artifact = Put(game, game.Bob, "Wall of Wood");
        var effects = game.Services.Effects;
        Assert.False(Allowed(game, steel, artifact));
        effects.Register(RuleEffects.CantBeBlockedByThisTurn(steel, ObjectFilter.Is(Cards.Types.CardType.Artifact)));
        var giant = Put(game, game.Bob, "Hill Giant");
        var golem = Put(game, game.Bob, "Juggernaut");
        Assert.True(Allowed(game, steel, giant));
        Assert.False(Allowed(game, steel, golem));
        effects.Register(AbilityEffects.Grant(steel, "Flying"));
        Assert.False(Allowed(game, steel, giant));
        var tern = Put(game, game.Bob, "Welkin Tern");
        Assert.False(Allowed(game, steel, tern));
        var drake = Put(game, game.Bob, "Cloud Elemental");
        Assert.False(Allowed(game, steel, drake));
        Assert.True(Allowed(game, steel, Put(game, game.Bob, "Serra Angel")), "flying, power 4, not an artifact: no restriction applies");
    }

    // CR 613.1f: the restriction is an ability of the creature and goes with the ability (it did not, on main).
    [Fact]
    public void ARestrictionPrintedOnACreatureIsLostWithItsAbilities()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(Allowed(game, steel, bears));
        var loss = AbilityEffects.LoseAll(steel);
        game.Services.Effects.Register(loss);
        Assert.True(Allowed(game, steel, bears));
        game.Services.Effects.Unregister(loss);
        Assert.False(Allowed(game, steel, bears));
    }

    // CR 611.2c, 613.11: a restriction a spell or ability made is not an ability of the creature.
    [Fact]
    public void AThisTurnRestrictionSurvivesTheCreatureLosingItsAbilitiesAndEndsAtCleanup()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Hill Giant");
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.CantBeBlockedByThisTurn(bears, ObjectFilter.Is(Cards.Types.CardType.Creature)));
        Assert.False(Allowed(game, bears, blocker));
        effects.Register(AbilityEffects.LoseAll(bears));
        Assert.False(Allowed(game, bears, blocker));
        effects.ExpireEndOfTurn();
        Assert.True(Allowed(game, bears, blocker)); // CR 514.2
    }

    // CR 506.4, 509.1a, 613.4: an animated land is a creature when blockers are declared, with the power it has then.
    [Fact]
    public void AnAnimatedLandBlocksAsACreatureWithItsCurrentPower()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var land = Put(game, game.Bob, "Forest");
        var effects = game.Services.Effects;
        Assert.False(Allowed(game, steel, land)); // not a creature
        effects.Register(TypeEffects.AddType(land, Cards.Types.CardType.Creature));
        effects.Register(PtEffects.AnimatedBasePt(land, 4, 4, untilEndOfTurn: false)); // power 4: may block it (was refused on main)
        Assert.True(Allowed(game, steel, land));
        var land2 = Put(game, game.Bob, "Forest");
        effects.Register(TypeEffects.AddType(land2, Cards.Types.CardType.Creature));
        effects.Register(PtEffects.AnimatedBasePt(land2, 2, 2, untilEndOfTurn: false)); // power 2: may not
        Assert.False(Allowed(game, steel, land2));
    }

    // CR 707.2: a copy has the ability, and so has a token copy; CR 109.5: it restricts the creatures of the player it attacks.
    [Fact]
    public void ACopyOfTheCreatureHasTheRestrictionAndFollowsItsNewController()
    {
        using var game = new TestGame();
        var beast = Put(game, game.Alice, "Questing Beast");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Alice, "Hill Giant");
        var copy = Assert.Single(TokenFactory.CreateCopies(beast, game.Bob, 1, game.Services.Zones));
        Assert.False(Allowed(game, copy, bears));
        Assert.True(Allowed(game, copy, giant));
        game.Leave(beast, ZoneType.Exile);
        Assert.False(Allowed(game, copy, bears), "the copy keeps it when the original has left");
    }

    // CR 109.5, 611.3a: control of the attacker changes; the restriction is about the new defender's creatures.
    [Fact]
    public void ControlOfTheAttackerChangesWhichCreaturesItRestricts()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var mine = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Alice, "Hill Giant");
        game.Services.Effects.Register(ControlEffects.Gain(steel, game.Bob));
        Assert.Same(game.Bob, steel.Controller);
        Assert.False(Allowed(game, steel, mine));
        Assert.True(Allowed(game, steel, giant));
    }

    // CR 708.2a, 708.8: face down it is a 2/2 with no abilities; face up it has the rule again, once.
    [Fact]
    public void ARestrictionIsOffWhileTheCreatureIsFaceDown()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(Allowed(game, steel, bears));
        steel.MarkFaceDown();
        Assert.True(Allowed(game, steel, bears));
        steel.TurnFaceUp();
        Assert.False(Allowed(game, steel, bears));
        Assert.Equal(1, game.Services.Effects.RegisteredEffects.Count(e =>
            DefinedEffects.RuleOf(e) is Layers.RuleChange.ForbidsBlock));
    }

    // CR 400.7: a creature that leaves and returns is a new object: the printed rule is back once; a this-turn rule is gone.
    [Fact]
    public void ALeavingAndReturningCreatureHasItsPrintedRuleOnceAndNoThisTurnRule()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Hill Giant");
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.CantBeBlockedByThisTurn(bears, ObjectFilter.Any));
        effects.Register(RuleEffects.CantBeBlockedByThisTurn(steel, ObjectFilter.Any));
        game.Leave(bears, ZoneType.Exile);
        game.Services.Zones.MoveCard(bears, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        game.Leave(steel, ZoneType.Exile);
        game.Services.Zones.MoveCard(steel, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.True(Allowed(game, bears, blocker), "the this-turn rule was about the old object");
        Assert.Equal(1, effects.RegisteredEffects.Count(e => DefinedEffects.RuleOf(e) is Layers.RuleChange.ForbidsBlock));
        Assert.True(Allowed(game, steel, blocker));
        Assert.False(Allowed(game, steel, Put(game, game.Bob, "Grizzly Bears")));
    }

    // CR 701.54c, 509.1b: the Ring-bearer can't be blocked by creatures with greater power; an animated land counts by power.
    [Fact]
    public void TheRingBearerCannotBeBlockedByGreaterPower()
    {
        using var game = new TestGame();
        var bearer = Put(game, game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.CantBeBlockedByThisTurn(bearer, ObjectFilter.PowerGreaterThanSource, untilEndOfTurn: false));
        Assert.False(Allowed(game, bearer, Put(game, game.Bob, "Hill Giant")));
        Assert.True(Allowed(game, bearer, Put(game, game.Bob, "Grizzly Bears")));
        var land = Put(game, game.Bob, "Forest");
        effects.Register(TypeEffects.AddType(land, Cards.Types.CardType.Creature));
        effects.Register(PtEffects.AnimatedBasePt(land, 1, 1, untilEndOfTurn: false));
        Assert.True(Allowed(game, bearer, land));
        effects.Register(PtEffects.AnimatedPump(land, 2, 0));
        Assert.False(Allowed(game, bearer, land));
    }

    // CR 506.2, 802.4: at three seats each defender is offered only its own legal pairs.
    [Fact]
    public void ThreeSeatsEachDefenderIsOfferedItsOwnLegalPairs()
    {
        using var game = new TestGame(carol: new());
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var bobBears = Put(game, game.Bob, "Grizzly Bears");
        var bobGiant = Put(game, game.Bob, "Hill Giant");
        var carolBears = Put(game, game.Carol, "Grizzly Bears");
        var carolGiant = Put(game, game.Carol, "Hill Giant");
        var effects = game.Services.Effects;
        var bob = CombatDeclarationRules.LegalBlocks([steel], [bobBears, bobGiant], effects);
        var carol = CombatDeclarationRules.LegalBlocks([steel], [carolBears, carolGiant], effects);
        Assert.Equal([bobGiant], bob.Keys);
        Assert.Equal([carolGiant], carol.Keys);
        Assert.False(Accepts(game, steel, carolBears));
        Assert.True(Accepts(game, steel, carolGiant));
    }

    // CR 509.1h: a restriction is checked as blockers are declared, never again.
    [Fact]
    public async Task ABlockerThatLaterWouldNotBeAbleToBlockStaysBlocking()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var steel = Table.Of(game).Put("Steel Leaf Champion");
        var giant = Put(game, game.Bob, "Hill Giant");
        var combatBlockers = new List<bool>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(steel, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(giant, steel)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            // CR 509.1b, 613.4: after the block the blocker shrinks to power 1, which the rule would now refuse.
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(giant, -2, 0));
            combatBlockers.Add(game.Game.Combat!.IsBlocking(giant));
            Assert.False(Accepts(game, steel, giant));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal([true], combatBlockers);
        Assert.Equal(20, game.Bob.LifeTotal); // blocked: no damage to the player
        Assert.Equal(ZoneType.Graveyard, giant.Zone); // and the damage was dealt to the blocker
    }

    // CR 509.1b: "can't be blocked by" that resolves after blockers are declared does not remove an existing block.
    [Fact]
    public async Task AThisTurnRestrictionThatResolvesAfterBlocksLeavesTheBlock()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bears = Table.Of(game).Put("Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bears, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(giant, bears)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Services.Effects.Register(RuleEffects.CantBeBlockedByThisTurn(bears, ObjectFilter.Any));
            Assert.True(game.Game.Combat!.IsBlocking(giant));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }
}
