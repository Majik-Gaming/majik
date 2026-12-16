using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.BlockingPairInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The pair-rule cards that have a generated definition (Majik-Gaming/majik#6406), built by name into real games: which
/// creature of a printed threshold, color, subtype or keyword each one may block or be blocked by (CR 509.1b), from the
/// printed words; that a definition gives each rule once; and that the rule is the creature's ability through a copy, a
/// control change, a blink, lost abilities and a simulated copy (CR 707.2, 109.5, 400.7, 613.1f).
/// </summary>
[Trait("Category", "Guard")]
public sealed class BlockingPairDefinitionsInAGameTests
{
    private static readonly string[] Written =
    [
        "Amrou Kithkin", "Bog Rats", "Brassclaw Orcs", "Fleet-Footed Monk", "Gibbering Hyenas", "Ironclaw Orcs",
        "Orcish Veteran", "Prowling Nightstalker", "Rampart Crawler", "Sacred Knight", "Stone Spirit", "Treetop Rangers",
        "Treetop Scout", "Brushfire Elemental",
    ];

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static int ForbiddingRules(TestGame game) =>
        game.Services.Effects.RegisteredEffects.Count(e => DefinedEffects.RuleOf(e) is RuleChange.ForbidsBlock);

    public static TheoryData<string, string, bool> CardsThatAttack() => new()
    {
        // CR 208.1: powers 1, 2 and 3 around each threshold.
        { "Amrou Kithkin", "Memnite", true }, { "Amrou Kithkin", "Grizzly Bears", true }, { "Amrou Kithkin", "Hill Giant", false },
        { "Fleet-Footed Monk", "Memnite", true }, { "Fleet-Footed Monk", "Grizzly Bears", false },
        { "Fleet-Footed Monk", "Hill Giant", false },
        { "Bog Rats", "Wall of Stone", false }, { "Bog Rats", "Hill Giant", true },
        { "Rampart Crawler", "Wall of Stone", false }, { "Rampart Crawler", "Grizzly Bears", true },
        // CR 105.2: both colors of "black and/or red", and neither.
        { "Sacred Knight", "Walking Corpse", false }, { "Sacred Knight", "Hill Giant", false },
        { "Sacred Knight", "Savannah Lions", true },
        { "Prowling Nightstalker", "Walking Corpse", true }, { "Prowling Nightstalker", "Grizzly Bears", false },
        { "Stone Spirit", "Serra Angel", false }, { "Stone Spirit", "Hill Giant", true },
        // "Except by creatures with flying": reach is not flying (CR 702.17b).
        { "Treetop Rangers", "Serra Angel", true }, { "Treetop Rangers", "Gloomwidow", false },
        { "Treetop Rangers", "Hill Giant", false },
        { "Treetop Scout", "Serra Angel", true }, { "Treetop Scout", "Gloomwidow", false },
    };

    [Theory]
    [MemberData(nameof(CardsThatAttack))]
    public void TheWrittenRuleJudgesTheBlockerAsTheLineSays(string attackerName, string blockerName, bool allowed)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, attackerName);
        Assert.Equal(1, ForbiddingRules(game));
        Assert.Equal(allowed, Allowed(game, attacker, Put(game, game.Bob, blockerName)));
    }

    public static TheoryData<string, string, bool> CardsThatBlock() => new()
    {
        { "Brassclaw Orcs", "Memnite", true }, { "Brassclaw Orcs", "Grizzly Bears", false }, { "Brassclaw Orcs", "Hill Giant", false },
        { "Ironclaw Orcs", "Memnite", true }, { "Ironclaw Orcs", "Grizzly Bears", false }, { "Ironclaw Orcs", "Hill Giant", false },
        { "Gibbering Hyenas", "Walking Corpse", false }, { "Gibbering Hyenas", "Grizzly Bears", true },
        // "White creatures with power 2 or greater": both halves are needed.
        { "Orcish Veteran", "Savannah Lions", false }, { "Orcish Veteran", "Amrou Kithkin", true },
        { "Orcish Veteran", "Hill Giant", true },
    };

    [Theory]
    [MemberData(nameof(CardsThatBlock))]
    public void TheWrittenRuleJudgesTheAttackerAsTheLineSays(string blockerName, string attackerName, bool allowed)
    {
        using var game = new TestGame();
        var blocker = Put(game, game.Bob, blockerName);
        var before = ForbiddingRules(game);
        Assert.Equal(1, before);
        var attacker = Put(game, game.Alice, attackerName);
        Assert.Equal(allowed, Allowed(game, attacker, blocker));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryWrittenCardIsPlayableWithACompleteRecord(int seats)
    {
        var names = Written.Append("Goblin Mutant").ToArray();
        Assert.Empty(Majik.Core.Api.CardPlayability.RefusedIn(names, EmbeddedCardRepository.Shared, seats));
        Assert.All(names, name => Assert.All(Majik.Core.CardData.CardRecords.All[name].Lines,
            line => Assert.True(line.IsProved, $"{name} line {line.Line}")));
    }

    // CR 506.4, 509.1a, 613.1d, 613.4: a land animated into a Wall creature is a Wall when blockers are declared.
    [Theory]
    [InlineData("Bog Rats")]
    [InlineData("Rampart Crawler")]
    public void AnAnimatedWallMayNotBlockIt(string attackerName)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, attackerName);
        var land = Put(game, game.Bob, "Forest");
        var effects = game.Services.Effects;
        effects.Register(TypeEffects.AddType(land, CardType.Creature));
        effects.Register(PtEffects.AnimatedBasePt(land, 0, 4, untilEndOfTurn: false));
        Assert.True(Allowed(game, attacker, land));
        effects.Register(TypeEffects.AddSubtype(land, CardSubtype.Wall));
        Assert.False(Allowed(game, attacker, land));
    }

    // CR 707.2: a copy has the rule; CR 613.1f, 708.2a: it goes with the ability.
    [Theory]
    [InlineData("Ironclaw Orcs", "Memnite", "Grizzly Bears")]
    [InlineData("Gibbering Hyenas", "Grizzly Bears", "Walking Corpse")]
    public void ACopyOfTheBlockerHasTheRestrictionAndLosesItWithItsAbilities(string blockerName, string may, string mayNot)
    {
        using var game = new TestGame();
        var original = Put(game, game.Bob, blockerName);
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones));
        game.Leave(original, ZoneType.Exile);
        var legal = Put(game, game.Alice, may);
        var illegal = Put(game, game.Alice, mayNot);
        Assert.Equal(1, ForbiddingRules(game));
        Assert.True(Allowed(game, legal, copy));
        Assert.False(Allowed(game, illegal, copy));
        var loss = AbilityEffects.LoseAll(copy);
        game.Services.Effects.Register(loss);
        Assert.True(Allowed(game, illegal, copy));
        game.Services.Effects.Unregister(loss);
        Assert.False(Allowed(game, illegal, copy));
    }

    // CR 109.5, 400.7: a new controller's blockers are judged by the same rule, and a returned creature has it once.
    [Theory]
    [InlineData("Treetop Scout", "Hill Giant", "Serra Angel")]
    [InlineData("Prowling Nightstalker", "Grizzly Bears", "Walking Corpse")]
    public void TheRuleFollowsControlAndReturnsOnceAfterABlink(string attackerName, string mayNot, string may)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, attackerName);
        var control = ControlEffects.Gain(attacker, game.Bob);
        game.Services.Effects.Register(control);
        Assert.False(Allowed(game, attacker, Put(game, game.Alice, mayNot)));
        Assert.True(Allowed(game, attacker, Put(game, game.Alice, may)));
        game.Services.Effects.Unregister(control);

        game.Leave(attacker, ZoneType.Exile);
        Assert.Equal(0, ForbiddingRules(game));
        game.Services.Zones.MoveCard(attacker, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        Assert.Equal(1, ForbiddingRules(game));
        Assert.False(Allowed(game, attacker, Put(game, game.Bob, mayNot)));
    }

    // CR 800.4a: the rule leaves with its owner; CR 802.4: the other defender is still judged by it.
    [Fact]
    public async Task AtThreeSeatsEachDefenderIsJudgedAndAConcededOwnerTakesTheRule()
    {
        using var game = new TestGame(carol: new());
        var orcs = Put(game, game.Carol, "Ironclaw Orcs");
        var rangers = Put(game, game.Alice, "Treetop Rangers");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Assert.False(Allowed(game, rangers, Put(game, game.Bob, "Hill Giant")));
        Assert.True(Allowed(game, rangers, Put(game, game.Bob, "Serra Angel")));
        Assert.False(Allowed(game, rangers, orcs));
        Assert.False(Allowed(game, bears, orcs));
        Assert.Equal(2, ForbiddingRules(game));
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        Assert.True(game.Carol.HasLost);
        Assert.Equal(1, ForbiddingRules(game));
    }

    // CR 613.1e, 802.4, 509.1b/h: recoloring a blocker changes the offer before blocks. Afterward, the block stands.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtThreeSeatsTheNightstalkerReadsTheBlockersColorAtDeclaration(bool changeController)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var stalker = Put(game, game.Alice, "Prowling Nightstalker");
        var bears = Put(game, game.Carol, "Grizzly Bears");
        var color = ColorEffects.BecomesColors(bears, [ManaColor.Black]);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(stalker, game.Carol)]));
        game.Script(game.Carol).QueueBlockers(new BlockPlan([new(bears, stalker)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.False(Allowed(game, stalker, bears));
            game.Services.Effects.Register(color);
            Assert.True(Allowed(game, stalker, bears));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Services.Effects.Unregister(color);
            Assert.False(Allowed(game, stalker, bears));
            var combat = game.Game.Combat!;
            Assert.True(combat.IsBlocking(bears));
            if (changeController)
            {
                // CR 506.4, 509.1h: the stolen blocker leaves combat and the attacker stays blocked.
                game.Services.Effects.Register(ControlEffects.Gain(bears, game.Bob));
                Assert.Same(game.Bob, bears.Controller);
                Assert.False(combat.IsBlocking(bears));
                Assert.True(combat.IsBlocked(stalker));
            }
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Carol.LifeTotal);
        var expectedZone = changeController ? ZoneType.Battlefield : ZoneType.Graveyard;
        Assert.Equal(expectedZone, bears.Zone);
        Assert.Equal(expectedZone, stalker.Zone);
    }

    // CR 707.10a analogue for the bot's simulated copies: a copy of a copy judges as the game does and changes nothing in it.
    [Fact]
    public void ASimulatedCopyOfACopyJudgesTheSameAndItsChangesStayInIt()
    {
        using var game = new TestGame();
        var orcs = Put(game, game.Bob, "Brassclaw Orcs");
        var knight = Put(game, game.Alice, "Sacred Knight");
        var vampire = Put(game, game.Bob, "Walking Corpse");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var first = GameStateCloner.Clone(game.Players);
        var second = GameStateCloner.Clone(first.Players);
        foreach (var fork in new[] { first, second })
        {
            Assert.False(BlockLegality.CanBlock((Permanent)fork.CardMap[vampire.InstanceId], (Permanent)fork.CardMap[knight.InstanceId], out _));
            Assert.False(BlockLegality.CanBlock((Permanent)fork.CardMap[orcs.InstanceId], (Permanent)fork.CardMap[bears.InstanceId], out _));
        }

        var forkOrcs = (Permanent)second.CardMap[orcs.InstanceId];
        forkOrcs.ActiveEffects!.Register(AbilityEffects.LoseAll(forkOrcs));
        Assert.True(BlockLegality.CanBlock(forkOrcs, (Permanent)second.CardMap[bears.InstanceId], out _));
        Assert.False(BlockLegality.CanBlock((Permanent)first.CardMap[orcs.InstanceId], (Permanent)first.CardMap[bears.InstanceId], out _));
        Assert.False(Allowed(game, bears, orcs));
    }

    // Both lines of Brushfire Elemental: the landfall pump changes its own power, not what the rule reads, which is the blocker's.
    [Fact]
    public async Task BrushfireElementalPumpedByLandfallStillCannotBeBlockedBySmallCreatures()
    {
        using var game = new TestGame();
        var elemental = Put(game, game.Alice, "Brushfire Elemental");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        await game.EnterAsync(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal(3, elemental.GetEffectivePower());
        Assert.Equal(1, ForbiddingRules(game));
        Assert.False(Allowed(game, elemental, bears));
        Assert.True(Allowed(game, elemental, giant));
    }

    // Both lines of Orcish Veteran in one combat: first strike is a combat keyword and makes no illegal block legal.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrcishVeteranWithFirstStrikeStillCannotBlockWhiteBigCreatures(bool activate)
    {
        using var game = new TestGame();
        var veteran = Put(game, game.Bob, "Orcish Veteran");
        var lions = Put(game, game.Alice, "Savannah Lions");
        var giant = Put(game, game.Alice, "Hill Giant");
        if (activate)
        {
            ManaPayment.Add(game, game.Bob, ManaPayment.Pay("{R}", 0, 0).Units);
            await game.ActivateAsync(game.Bob, veteran.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().Single());
            await game.ResolveAsync();
        }

        Assert.Equal(activate, CombatAbilities.HasKeyword(veteran, "First strike"));
        Assert.False(Allowed(game, lions, veteran));
        Assert.True(Allowed(game, giant, veteran));
    }

    // The first strike line alone, and in combat beside the restriction: the veteran strikes first at a creature it may block.
    [Fact]
    public async Task OrcishVeteranStrikesFirstWhenItBlocksACreatureItMay()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var veteran = Put(game, game.Bob, "Orcish Veteran");
        var vanguard = Put(game, game.Alice, "Walking Corpse");
        ManaPayment.Add(game, game.Bob, ManaPayment.Pay("{R}", 0, 0).Units);
        await game.ActivateAsync(game.Bob, veteran.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().Single());
        await game.ResolveAsync();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(vanguard, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(veteran, vanguard)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(ZoneType.Graveyard, vanguard.Zone);
        Assert.Equal(ZoneType.Battlefield, veteran.Zone);
    }

    // 64 attackers against 64 definition-built blockers: the offer, judge, repair and bot agree.
    [Fact]
    public void SixtyFourOrcsAgainstSixtyFourAttackersAreOfferedOnlyWhatTheyMayBlock()
    {
        using var game = new TestGame();
        var small = Enumerable.Range(0, 32).Select(_ => Put(game, game.Alice, "Memnite")).ToArray();
        var big = Enumerable.Range(0, 32).Select(_ => Put(game, game.Alice, "Grizzly Bears")).ToArray();
        var attackers = small.Concat(big).ToArray();
        var blockers = Enumerable.Range(0, 64).Select(_ => Put(game, game.Bob, "Ironclaw Orcs")).ToArray();
        var offer = CombatDeclarationRules.LegalBlocks(attackers, blockers, game.Services.Effects);
        Assert.Equal(64, offer.Count);
        Assert.All(offer.Values, legal => Assert.Equal(small.Length, legal.Count));
        var request = BlockingRestrictionInAGameTests.Request(game, game.Bob, attackers);
        var illegal = new BlockPlan([.. blockers.Select(b => new BlockerDeclaration(b, big[0]))]);
        Assert.NotNull(request.Check(illegal));
        Assert.Null(request.Check(request.Repair(illegal)));
        var legalPlan = new BlockPlan([.. blockers.Select((b, i) => new BlockerDeclaration(b, small[i % small.Length]))]);
        Assert.Null(request.Check(legalPlan));

        // With extra toughness the bot would take either block if the restriction did not apply.
        foreach (var blocker in blockers)
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(blocker, 0, 1));
        var context = game.Context(game.Bob).Declaring(request);
        var botPlan = new CombatPolicy(ArchetypeWeights.Default).PickBlockers(context, game.Bob, attackers, blockers);
        Assert.Null(request.Check(botPlan));
        Assert.Equal(small.Length, botPlan.Blockers.Count);
        Assert.True(small.ToHashSet().SetEquals(botPlan.Blockers.Select(pair => pair.Attacker)));
    }
}
