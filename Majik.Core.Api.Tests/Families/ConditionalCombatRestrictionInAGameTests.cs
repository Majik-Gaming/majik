using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Majik-Gaming/majik#6269 (PR 1 of #6191) — the combat restrictions that depend on a state of the creature or on what its
/// controller controls ("can't attack or block unless C", "can't block unless / if C", "can't be blocked as long as / if C"),
/// in real games. Every question is asked of the offer and of the declaration judge, which must give the same answer.
/// </summary>
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ConditionalCombatRestrictionFamily))]
[PlaysFamily(ConditionalCombatRestrictionFamily.FamilyName)]
public sealed class ConditionalCombatRestrictionInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => ConditionalCombatRestrictionProofTests.Plays(name, Variant.Plain), containedFaults: true);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    /// <summary>CR 508.1a, 508.1c: the offer of attackers and the judge of a declaration, which must agree.</summary>
    internal static bool CanAttack(TestGame game, Permanent creature)
    {
        var attacker = creature.Controller!;
        var effects = game.Services.Effects;
        var eligible = CombatDeclarationRules.EligibleAttackers(attacker, game.Players, effects);
        var offered = eligible.Contains(creature);
        var defender = game.Players.First(p => !ReferenceEquals(p, attacker));
        var request = new AttackRequest(attacker, eligible, game.Players, effects, game.Services.AttackRestrictions);
        var judged = request.Check(new CombatPlan([new AttackerDeclaration(creature, defender)])) is null;
        Assert.Equal(offered, judged);
        return offered;
    }

    /// <summary>CR 509.1a, 509.1b: the offer of blocks and the judge of a declaration, which must agree.</summary>
    internal static bool CanBlock(TestGame game, Permanent blocker, Permanent attacker)
    {
        var effects = game.Services.Effects;
        var defender = blocker.Controller!;
        var eligible = CombatDeclarationRules.EligibleBlockers(defender, effects);
        var offered = CombatDeclarationRules.LegalBlocks([attacker], eligible, effects)
            .TryGetValue(blocker, out var attackers) && attackers.Contains(attacker);
        var request = new BlockRequest(defender, [attacker], eligible, effects, game.Services.AttackRestrictions);
        var judged = request.Check(new BlockPlan([new BlockerDeclaration(blocker, attacker)])) is null;
        Assert.Equal(offered, judged);
        return offered;
    }

    private static Permanent Attach(TestGame game, Player player, string attachment, Permanent host)
    {
        var attached = Put(game, player, attachment);
        using var scope = game.Game.EnterScope();
        attached.AttachTo(host);
        return attached;
    }

    // CR 508.1c, 509.1b: "can't attack or block unless C", with C false and then true. The enabler is put beside the
    // creature; with an enabler the opponent controls the answer stays false (CR 109.5).
    [Theory]
    [InlineData("Blind-Spot Giant", "Hill Giant")]
    [InlineData("Tiger-Dillo", "Craw Wurm")]
    [InlineData("Rhonas the Indomitable", "Craw Wurm")]
    [InlineData("Training Drone", "Bonesplitter")]
    public void ACreatureThatCannotAttackOrBlockUnlessItsConditionHolds(string name, string enabler)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanAttack(game, creature), "attack with the condition false");
        Assert.False(CanBlock(game, creature, foe), "block with the condition false");
        if (name != "Training Drone")
        {
            Put(game, game.Bob, enabler);
            Assert.False(CanAttack(game, creature), "an opponent's enabler does not count");
        }
        if (name == "Training Drone") Attach(game, game.Alice, enabler, creature);
        else Put(game, game.Alice, enabler);
        Assert.True(CanAttack(game, creature), "attack with the condition true");
        Assert.True(CanBlock(game, creature, foe), "block with the condition true");
    }

    [Theory]
    [InlineData("Vigean Hydropon")]
    [InlineData("Grakk the Pacifist")]
    public void ACreatureThatCannotAttackOrBlockAtAll(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        creature.Counters.Add(Counters.CounterType.PlusOnePlusOne, 5);
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanAttack(game, creature));
        Assert.False(CanBlock(game, creature, foe));
    }

    [Theory]
    [InlineData("Felhide Brawler", "Hurloon Minotaur")]
    [InlineData("Howlpack Wolf", "Young Wolf")]
    [InlineData("Marauding Boneslasher", "Walking Corpse")]
    [InlineData("Mindless Null", "Vampire Nighthawk")]
    [InlineData("Olog-hai Crusher", "Raging Goblin")]
    public void ACreatureThatCannotBlockUnlessYouControlTheOther(string name, string enabler)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Bob, name);
        var foe = Put(game, game.Alice, "Grizzly Bears");
        Assert.False(CanBlock(game, creature, foe));
        Put(game, game.Alice, enabler);
        Assert.False(CanBlock(game, creature, foe), "an opponent's enabler does not count");
        Put(game, game.Bob, enabler);
        Assert.True(CanBlock(game, creature, foe));
    }

    [Theory]
    [InlineData("Branded Brawlers")]
    [InlineData("Veteran Brawlers")]
    public void ACreatureThatCannotBlockWhileYouControlAnUntappedLand(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Bob, name);
        var foe = Put(game, game.Alice, "Grizzly Bears");
        Assert.True(CanBlock(game, creature, foe));
        var land = Put(game, game.Bob, "Forest");
        Assert.False(CanBlock(game, creature, foe));
        using (game.Game.EnterScope()) land.Tap();
        Assert.True(CanBlock(game, creature, foe), "a tapped land does not count");
    }

    [Theory]
    [InlineData("Metathran Elite", "Holy Strength")]
    [InlineData("Geordi La Forge, Innovator", "Borg Scout Sphere")]
    [InlineData("Swimmer in Nightmares", "Ashiok, Nightmare Weaver")]
    public void ACreatureThatCannotBeBlockedOnceItsEnablerIsThere(string name, string enabler)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        var blocker = Put(game, game.Bob, "Craw Wurm");
        Assert.True(CanBlock(game, blocker, creature));
        if (name == "Metathran Elite") Attach(game, game.Alice, enabler, creature);
        else Put(game, game.Alice, enabler);
        Assert.False(CanBlock(game, blocker, creature));
    }

    // CR 506.5: "attacking alone" is a state of the attacker as blockers are declared.
    [Theory]
    [InlineData("Dream Prowler")]
    [InlineData("Yuan-Ti Malison")]
    public void ACreatureThatCannotBeBlockedWhileItAttacksAlone(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        var other = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        LiveAttack.Declare(game.Alice, game.Bob, creature);
        Assert.False(CanBlock(game, blocker, creature));
        LiveAttack.Declare(game.Alice, game.Bob, other);
        Assert.True(CanBlock(game, blocker, creature), "no longer alone");
    }

    [Fact]
    public void JeskaiInfiltratorCannotBeBlockedWhileYouControlNoOtherCreatures()
    {
        using var game = new TestGame();
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        Assert.False(CanBlock(game, blocker, infiltrator));
        var other = Put(game, game.Alice, "Grizzly Bears");
        Assert.True(CanBlock(game, blocker, infiltrator));
        game.Leave(other, Zones.ZoneType.Graveyard);
        Assert.False(CanBlock(game, blocker, infiltrator));
    }

    // CR 613.4: the power after the layers.
    [Fact]
    public void StatureCannotBeBlockedWhileHerPowerIsOneOrLess()
    {
        using var game = new TestGame();
        var stature = Put(game, game.Alice, "Stature, Size Shifter");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        Assert.False(CanBlock(game, blocker, stature));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(stature, 1, 1));
        Assert.True(CanBlock(game, blocker, stature));
    }

    [Fact]
    public void TechnodromeCannotAttackOrBlockUnlessItsPowerIsSixOrGreater()
    {
        using var game = new TestGame();
        var technodrome = Put(game, game.Alice, "Technodrome");
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanAttack(game, technodrome));
        Assert.False(CanBlock(game, technodrome, foe));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(technodrome, 3, 3));
        Assert.True(CanAttack(game, technodrome));
        Assert.True(CanBlock(game, technodrome, foe));
    }

    [Fact]
    public void SlumberingDragonNeedsFiveCounters()
    {
        using var game = new TestGame();
        var dragon = Put(game, game.Alice, "Slumbering Dragon");
        var foe = Put(game, game.Bob, "Serra Angel");
        dragon.Counters.Add(Counters.CounterType.PlusOnePlusOne, 4);
        Assert.False(CanAttack(game, dragon));
        Assert.False(CanBlock(game, dragon, foe));
        dragon.Counters.Add(Counters.CounterType.PlusOnePlusOne, 1);
        Assert.True(CanAttack(game, dragon));
        Assert.True(CanBlock(game, dragon, foe));
    }

    private static int Rules(TestGame game, Permanent creature) =>
        game.Services.Effects.RegisteredEffects.Count(e => e is DefinedStaticEffect rule && rule.Anchor == creature
            && DefinedEffects.RuleOf(e) is RuleChange.CantBlock);

    private static void Die(TestGame game, Permanent creature) => game.Leave(creature, ZoneType.Graveyard);

    // CR 509.1b, 611.3a: the condition is read as blockers are declared, not as attackers were.
    [Fact]
    public async Task TheStateAsBlockersAreDeclaredDecides()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var infiltrator = Table.Of(game).Put("Jeskai Infiltrator");
        var company = Put(game, game.Alice, "Grizzly Bears");
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(infiltrator, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.True(CanBlock(game, Put(game, game.Bob, "Craw Wurm"), infiltrator), "Alice controls another creature");
            Assert.False(CanBlock(game, brawler, infiltrator), "no other Minotaur yet");
            Die(game, company);
            Put(game, game.Bob, "Hurloon Minotaur");
            Assert.False(CanBlock(game, brawler, infiltrator), "Alice controls no other creature now");
            return PriorityAction.Pass;
        });
        game.Script(game.Bob).QueueBlockers(BlockPlan.None);
        await game.RunTurnAsync(game.Alice);
        Assert.True(game.Bob.LifeTotal < 20);
    }

    // CR 509.1h, 506.4: a later change removes no blocker.
    [Fact]
    public async Task ABlockStaysWhenTheConditionChangesAfterwards()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bears = Table.Of(game).Put("Grizzly Bears");
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var minotaur = Put(game, game.Bob, "Hurloon Minotaur");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(bears, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(brawler, bears)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Die(game, minotaur);
            Assert.False(CanBlock(game, brawler, bears));
            Assert.True(game.Game.Combat!.IsBlocking(brawler));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }

    // CR 509.1h: a creature that was blocked stays blocked when it becomes unblockable afterwards.
    [Fact]
    public async Task ACreatureThatBecomesUnblockableAfterBlocksStaysBlocked()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var infiltrator = Table.Of(game).Put("Jeskai Infiltrator");
        var company = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(infiltrator, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, infiltrator)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Die(game, company);
            Assert.False(CanBlock(game, blocker, infiltrator), "Alice controls no other creature now");
            Assert.True(game.Game.Combat!.IsBlocking(blocker));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    // CR 707.2, 614.12: a creature that enters as a copy has the copied rule, read for its own controller.
    [Fact]
    public async Task ACreatureThatEntersAsACopyHasTheRule()
    {
        using var game = new TestGame();
        var donor = Put(game, game.Bob, "Felhide Brawler");
        Put(game, game.Bob, "Hurloon Minotaur");
        var foe = Put(game, game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(donor);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        Assert.Equal("Felhide Brawler", game.Services.Effects.Compute(clone).Name);
        Assert.False(CanBlock(game, clone, foe), "Bob's Minotaurs are not Alice's");
        Put(game, game.Alice, "Hurloon Minotaur");
        Assert.True(CanBlock(game, clone, foe));
    }

    // CR 508.1c, 506.4: a creature already attacking keeps attacking when its condition fails.
    [Fact]
    public async Task AnAttackStaysWhenTheConditionChangesAfterwards()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var giant = Table.Of(game).Put("Blind-Spot Giant");
        var other = Put(game, game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(giant, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Die(game, other);
            Assert.True(game.Game.Combat!.IsAttacking(giant));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20 - giant.GetEffectivePower(), game.Bob.LifeTotal);
    }

    [Fact]
    public void TwoCreaturesThatEnableEachOtherAttackTogether()
    {
        using var game = new TestGame();
        var one = Put(game, game.Alice, "Blind-Spot Giant");
        var two = Put(game, game.Alice, "Blind-Spot Giant");
        var request = new AttackRequest(game.Alice, CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects),
            game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        Assert.Null(request.Check(new CombatPlan([new(one, game.Bob), new(two, game.Bob)])));
    }

    // CR 109.5: "you" is whoever controls the creature now, and the counted object's controller now.
    [Fact]
    public void YouFollowsTheControllerOfTheCreatureAndOfWhatIsCounted()
    {
        using var game = new TestGame();
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var minotaur = Put(game, game.Bob, "Hurloon Minotaur");
        var mine = Put(game, game.Bob, "Grizzly Bears");
        var foe = Put(game, game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects;
        Assert.True(CanBlock(game, brawler, foe));
        var taken = ControlEffects.Gain(minotaur, game.Alice);
        effects.Register(taken);
        Assert.False(CanBlock(game, brawler, foe), "the other Minotaur is Alice's now");
        effects.Register(ControlEffects.Gain(brawler, game.Alice));
        Assert.True(CanBlock(game, brawler, mine), "both are Alice's now");
    }

    // CR 613.1d, 205.3: a layer effect that takes the type away takes the permanent out of the count.
    [Fact]
    public void APermanentThatIsNoLongerWhatTheConditionNamesDoesNotCount()
    {
        using var game = new TestGame();
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var minotaur = Put(game, game.Bob, "Hurloon Minotaur");
        var foe = Put(game, game.Alice, "Grizzly Bears");
        Assert.True(CanBlock(game, brawler, foe));
        game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(minotaur));
        Assert.False(CanBlock(game, brawler, foe));
    }

    // CR 506.4, 613.1d: an animated land is a creature you control, and still a land.
    [Fact]
    public void AnAnimatedLandCountsAsACreatureAndStillAsALand()
    {
        using var game = new TestGame();
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        var brawlers = Put(game, game.Bob, "Branded Brawlers");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        var forest = Put(game, game.Alice, "Forest");
        var theirs = Put(game, game.Bob, "Forest");
        var effects = game.Services.Effects;
        Assert.False(CanBlock(game, blocker, infiltrator));
        Assert.False(CanBlock(game, brawlers, infiltrator));
        foreach (var land in new[] { forest, theirs })
        {
            effects.Register(TypeEffects.AddType(land, CardType.Creature));
            effects.Register(PtEffects.AnimatedBasePt(land, 2, 2, untilEndOfTurn: false));
        }

        Assert.True(CanBlock(game, blocker, infiltrator), "Alice controls another creature");
        Assert.False(CanBlock(game, brawlers, infiltrator), "Bob's animated Forest is still an untapped land");
    }

    // CR 613.1f: the rule is an ability of the creature and goes with the ability.
    [Theory]
    [InlineData("Blind-Spot Giant")]
    [InlineData("Vigean Hydropon")]
    public void TheRuleIsLostWithTheCreaturesAbilities(string name)
    {
        using var game = new TestGame();
        var creature = Put(game, game.Alice, name);
        creature.Counters.Add(Counters.CounterType.PlusOnePlusOne, 5);
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanBlock(game, creature, foe));
        var loss = AbilityEffects.LoseAll(creature);
        game.Services.Effects.Register(loss);
        Assert.True(CanBlock(game, creature, foe));
        Assert.True(CanAttack(game, creature));
        game.Services.Effects.Unregister(loss);
        Assert.False(CanBlock(game, creature, foe));
    }

    // CR 708.2a, 708.8: no abilities face down; the rule once when turned up.
    [Fact]
    public void TheRuleIsOffWhileTheCreatureIsFaceDown()
    {
        using var game = new TestGame();
        var prowler = Put(game, game.Alice, "Dream Prowler");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        LiveAttack.Declare(game.Alice, game.Bob, prowler);
        Assert.False(CanBlock(game, blocker, prowler));
        prowler.MarkFaceDown();
        Assert.True(CanBlock(game, blocker, prowler));
        prowler.TurnFaceUp();
        Assert.False(CanBlock(game, blocker, prowler));
        Assert.Equal(1, game.Services.Effects.RegisteredEffects.Count(e => DefinedEffects.RuleOf(e) is RuleChange.CantBeBlocked));
    }

    // CR 707.2, 109.5: a token copy has the rule, is read for its own controller, and "another" leaves itself out.
    [Fact]
    public void ATokenCopyHasTheRuleForItsOwnController()
    {
        using var game = new TestGame();
        var giant = Put(game, game.Alice, "Blind-Spot Giant");
        Put(game, game.Alice, "Hill Giant");
        var foe = Put(game, game.Alice, "Grizzly Bears");
        var copy = Assert.Single(TokenFactory.CreateCopies(giant, game.Bob, 1, game.Services.Zones));
        Assert.False(CanBlock(game, copy, foe), "the copy is the only Giant Bob controls, and it is not another");
        Put(game, game.Bob, "Hill Giant");
        Assert.True(CanBlock(game, copy, foe));
    }

    // CR 707.2, 514.2: a creature that becomes a copy has the rule, and loses it when the copy effect ends.
    [Fact]
    public void ACreatureThatBecomesACopyHasTheRuleForAsLongAsItIsOne()
    {
        using var game = new TestGame();
        var hydropon = Put(game, game.Alice, "Vigean Hydropon");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var foe = Put(game, game.Alice, "Hill Giant");
        var effects = game.Services.Effects;
        Assert.True(CanBlock(game, bears, foe));
        CopyEffects.RegisterCopy(effects, bears, hydropon, expiresAtEndOfTurn: true);
        bears.Counters.Add(Counters.CounterType.PlusOnePlusOne, 5);
        Assert.False(CanBlock(game, bears, foe));
        effects.ExpireEndOfTurn();
        Assert.True(CanBlock(game, bears, foe));
    }

    // CR 400.7: a creature that leaves and returns is a new object with its printed rule once.
    [Fact]
    public void ALeavingAndReturningCreatureHasItsRuleOnce()
    {
        using var game = new TestGame();
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var foe = Put(game, game.Alice, "Grizzly Bears");
        Assert.Equal(1, Rules(game, brawler));
        game.Leave(brawler, ZoneType.Exile);
        Assert.Equal(0, Rules(game, brawler));
        game.Services.Zones.MoveCard(brawler, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.Equal(1, Rules(game, brawler));
        Assert.False(CanBlock(game, brawler, foe));
    }

    // CR 611.3a: another effect that says the same thing ends without ending the creature's own rule, and the other way round.
    [Fact]
    public void TheCreaturesRuleAndAnotherThatSaysTheSameAreApart()
    {
        using var game = new TestGame();
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        var blocker = Put(game, game.Bob, "Craw Wurm");
        var effects = game.Services.Effects;
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotBeBlocked, infiltrator));
        effects.ExpireEndOfTurn();
        Assert.False(CanBlock(game, blocker, infiltrator), "its own rule stays");
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotBeBlocked, infiltrator));
        var other = Put(game, game.Alice, "Grizzly Bears");
        Assert.False(CanBlock(game, blocker, infiltrator), "the other effect stays when its own condition fails");
        effects.ExpireEndOfTurn();
        Assert.True(CanBlock(game, blocker, infiltrator));
        Assert.NotNull(other);
    }

    // CR 802.4: at three and four seats, with a planeswalker attacked, only the controller's own permanents count.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void AtMoreSeatsOnlyTheControllersPermanentsCount(int seats)
    {
        using var game = new TestGame(carol: new(), dave: seats == 4 ? new() : null);
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        var swimmer = Put(game, game.Alice, "Swimmer in Nightmares");
        foreach (var opponent in game.Players.Skip(1))
        {
            Put(game, opponent, "Ashiok, Nightmare Weaver");
            Put(game, opponent, "Hurloon Minotaur");
        }

        var walker = Put(game, game.Carol, "Jace Beleren");
        LiveAttack.Declare(game.Alice, walker, infiltrator, swimmer);
        foreach (var opponent in game.Players.Skip(1))
        {
            var blocker = Put(game, opponent, "Craw Wurm");
            Assert.True(CanBlock(game, blocker, swimmer), "an opponent's Ashiok does not count");
            Assert.True(CanBlock(game, blocker, infiltrator), "the Swimmer is another creature of Alice's");
        }

        Die(game, swimmer);
        foreach (var opponent in game.Players.Skip(1))
            Assert.False(CanBlock(game, Put(game, opponent, "Craw Wurm"), infiltrator));
    }

    // CR 509.1c: a requirement never overrides a restriction.
    [Fact]
    public void ARequirementDoesNotMakeARestrictedCreatureBlock()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(bears, "MustBeBlockedByAllAble"));
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var request = BlockingRestrictionInAGameTests.Request(game, game.Bob, bears);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(BlockPlan.None));
        Assert.NotNull(request.Check(new BlockPlan([new(brawler, bears)])));
        Put(game, game.Bob, "Hurloon Minotaur");
        var with = BlockingRestrictionInAGameTests.Request(game, game.Bob, bears);
        Assert.Equal(2, with.RequirementsToObey);
        Assert.NotNull(with.Check(BlockPlan.None));
    }

    [Fact]
    public void ALureOnACreatureThatCannotBeBlockedAsksForNothing()
    {
        using var game = new TestGame();
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        game.Services.Effects.Register(AbilityEffects.Grant(infiltrator, "MustBeBlockedByAllAble"));
        Put(game, game.Bob, "Craw Wurm");
        var request = BlockingRestrictionInAGameTests.Request(game, game.Bob, infiltrator);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Empty(request.Default.Blockers);
    }

    // CR 702.111b, 509.1b: menace beside the condition counts only the creatures that may block.
    [Fact]
    public void MenaceAndFlyingApplyBesideTheCondition()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(bears, "Menace"));
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var giant = Put(game, game.Bob, "Hill Giant");
        var request = BlockingRestrictionInAGameTests.Request(game, game.Bob, bears);
        Assert.NotNull(request.Check(new BlockPlan([new(brawler, bears), new(giant, bears)])));
        Assert.Empty(request.Repair(new BlockPlan([new(brawler, bears), new(giant, bears)])).Blockers);
        game.Services.Effects.Register(AbilityEffects.Grant(bears, "Flying"));
        var minotaur = Put(game, game.Bob, "Hurloon Minotaur");
        Assert.False(CanBlock(game, brawler, bears), "flying still applies");
        Assert.NotNull(minotaur);
    }

    // CR 509.1b: neither the default nor the repair of an illegal declaration offers a refused pair.
    [Fact]
    public void TheDefaultAndTheRepairNeverOfferARefusedPair()
    {
        using var game = new TestGame();
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        Die(game, bears);
        var wurm = Put(game, game.Alice, "Craw Wurm");
        game.Services.Effects.Register(AbilityEffects.Grant(wurm, "MustBeBlockedByAllAble"));
        Die(game, wurm);
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var blocker = Put(game, game.Bob, "Hill Giant");
        var request = new BlockRequest(game.Bob, [infiltrator], [brawler, blocker], game.Services.Effects);
        Assert.Empty(request.Default.Blockers);
        Assert.Empty(request.Repair(new BlockPlan([new(blocker, infiltrator), new(brawler, infiltrator)])).Blockers);
    }

    // A fork of the game judges the condition on its own board: a change on one side does not reach the other.
    [Fact]
    public void AForkOfTheGameJudgesTheConditionOnItsOwnBoard()
    {
        using var game = new TestGame();
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var minotaur = Put(game, game.Bob, "Hurloon Minotaur");
        var wurm = Put(game, game.Bob, "Craw Wurm");
        var infiltrator = Put(game, game.Alice, "Jeskai Infiltrator");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        LiveAttack.Declare(game.Alice, game.Bob, infiltrator, bears);
        var fork = Majik.Core.Simulation.GameStateCloner.Clone(game.Players);
        Permanent Forked(Permanent original) => (Permanent)fork.CardMap[original.InstanceId];
        static bool Blocks(Permanent blocker, Permanent attacker) => BlockLegality.CanBlock(blocker, attacker, out _);

        Die(game, minotaur);
        Assert.False(Blocks(brawler, bears), "the game: no other Minotaur now");
        Assert.True(Blocks(Forked(brawler), Forked(bears)), "the fork still has its Minotaur");

        var forked = Forked(bears);
        forked.Controller!.Zones.Battlefield.RemoveCard(forked);
        Assert.False(Blocks(Forked(wurm), Forked(infiltrator)), "the fork: Alice controls no other creature");
        Assert.True(Blocks(wurm, infiltrator), "the game: she still does");
    }

    private static void Forbid(TestGame game, Permanent creature, ObjectFilter when, CombatRestriction what) =>
        RuleEffects.StaticCombatRestrictions(Selector.SourceMatching(when), what)
            .Materialize(new FrameBuildContext(creature, 0, game.Services.Effects));

    private static long Reads(TestGame game, Action offer)
    {
        var before = game.Services.Effects.RuleSelectorReads;
        offer();
        return game.Services.Effects.RuleSelectorReads - before;
    }

    // The bound of the plan: an offer reads a condition that asks only about a player once for that player, however many
    // creatures carry it, and never once for each pair.
    [Fact]
    public void AnOfferReadsAConditionAboutAPlayerOnceForThatPlayer()
    {
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, 3).Select(_ => Put(game, game.Alice, "Grizzly Bears")).ToArray();
        var flyer = ObjectFilter.YouControlA(ObjectFilter.HasKeyword("Flying"));
        foreach (var attacker in attackers) Forbid(game, attacker, flyer, CombatRestriction.CannotBeBlocked);
        var blockers = Enumerable.Range(0, 4).Select(_ => Put(game, game.Bob, "Mindless Null")).ToArray();
        Put(game, game.Bob, "Vampire Nighthawk");

        Assert.Equal(1, Reads(game, () => CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects)));
        Assert.Equal(2, Reads(game, () => Assert.Equal(0,
            new BlockRequest(game.Bob, attackers, blockers, game.Services.Effects).RequirementsToObey)));
        Assert.Equal(2, Reads(game, () => Assert.Equal(4,
            CombatDeclarationRules.LegalBlocks(attackers, blockers, game.Services.Effects).Count)));
    }

    // A condition about the creature itself ("counters on it") is read for each creature.
    [Fact]
    public void AnOfferReadsAConditionAboutTheCreatureForEachCreature()
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var blockers = Enumerable.Range(0, 4).Select(_ => Put(game, game.Bob, "Vigean Hydropon")).ToArray();
        Assert.Equal(4, Reads(game, () => _ = new BlockRequest(game.Bob, [attacker], blockers, game.Services.Effects).RequirementsToObey));
    }

    // "Another" is about the creature too, but what it counts is its controller's: the permanents are read once for the
    // player, and each creature only leaves itself out (CR 109.5).
    [Theory]
    [InlineData("Felhide Brawler", "Hurloon Minotaur")]
    [InlineData("Howlpack Wolf", "Howlpack Wolf")]
    [InlineData("Marauding Boneslasher", "Marauding Boneslasher")]
    public void AnOfferReadsWhatAnotherCountsOnceForThePlayer(string name, string enabler)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var blockers = Enumerable.Range(0, 4).Select(_ => Put(game, game.Bob, name)).ToArray();
        Put(game, game.Bob, enabler);
        Assert.Equal(1, Reads(game, () => Assert.Equal(4,
            CombatDeclarationRules.LegalBlocks([attacker], blockers, game.Services.Effects).Count)));
    }

    // The one permanent that matches is the creature itself for one of them and another for the rest.
    [Fact]
    public void TheOnlyMatchIsAnotherForEveryCreatureButItself()
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Blind-Spot Giant");
        var others = Enumerable.Range(0, 2).Select(_ => Put(game, game.Bob, "Grizzly Bears")).ToArray();
        var noOtherGiant = !ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Giant) & ObjectFilter.Other);
        foreach (var bears in others) Forbid(game, bears, noOtherGiant, CombatRestriction.CannotBlock);
        Assert.Equal(1, Reads(game, () => Assert.Equal(others,
            CombatDeclarationRules.LegalBlocks([attacker], [giant, .. others], game.Services.Effects).Keys)));
    }

    // CR 109.5: the same words on two creatures answer differently when they speak of "another": the Giant is not another
    // Giant for itself, and is one for the creature beside it. Neither order of the offer may lend one the other's answer.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnswerAboutOneCreatureIsNotGivenToAnother(bool giantLast)
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var noOtherGiant = !ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Giant) & ObjectFilter.Other);
        Forbid(game, giant, noOtherGiant, CombatRestriction.CannotBlock);
        Forbid(game, bears, noOtherGiant, CombatRestriction.CannotBlock);
        Permanent[] offered = giantLast ? [bears, giant] : [giant, bears];
        var blocks = CombatDeclarationRules.LegalBlocks([attacker], offered, game.Services.Effects);
        Assert.Equal([bears], blocks.Keys);
        Assert.Equal([bears], CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects));
    }

    // CR 109.5: the same words read for two players are two answers.
    [Fact]
    public void AnAnswerAboutOnePlayerIsNotGivenToAnother()
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var blocker = Put(game, game.Bob, "Grizzly Bears");
        Put(game, game.Bob, "Vampire Nighthawk");
        var noFlyer = !ObjectFilter.YouControlA(ObjectFilter.HasKeyword("Flying"));
        Forbid(game, blocker, noFlyer, CombatRestriction.CannotBlock);
        Forbid(game, attacker, noFlyer, CombatRestriction.CannotBeBlocked);
        Assert.Empty(CombatDeclarationRules.LegalBlocks([attacker], [blocker], game.Services.Effects));
        Assert.Empty(new BlockRequest(game.Bob, [attacker], [blocker], game.Services.Effects).Default.Blockers);
        Put(game, game.Alice, "Vampire Nighthawk");
        Assert.Single(CombatDeclarationRules.LegalBlocks([attacker], [blocker], game.Services.Effects));
    }

    // An answer lasts one offer: the next one reads the game as it is then, through the same request too.
    [Fact]
    public void TheNextOfferReadsTheGameAsItIsThen()
    {
        using var game = new TestGame();
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var brawlers = Put(game, game.Bob, "Branded Brawlers");
        var land = Put(game, game.Bob, "Forest");
        var request = new BlockRequest(game.Bob, [attacker], [brawlers], game.Services.Effects);
        Assert.NotNull(request.Check(new BlockPlan([new(brawlers, attacker)])));
        using (game.Game.EnterScope()) land.Tap();
        Assert.Null(request.Check(new BlockPlan([new(brawlers, attacker)])));
    }

    // CR 509.1b–c: a creature its own condition keeps from blocking is left out before requirements are counted. A lure on
    // an attacker with menace can be obeyed only by two blockers, so one restricted creature leaves no requirement at all.
    [Fact]
    public void ALureCountsOnlyTheBlockersTheirConditionsAllow()
    {
        using var game = new TestGame();
        var lure = Put(game, game.Alice, "Craw Wurm");
        game.Services.Effects.Register(AbilityEffects.Grant(lure, "MustBeBlockedByAllAble"));
        game.Services.Effects.Register(AbilityEffects.Grant(lure, "Menace"));
        LiveAttack.Declare(game.Alice, game.Bob, lure);
        var restricted = Put(game, game.Bob, "Mindless Null");
        var free = Put(game, game.Bob, "Grizzly Bears");
        BlockRequest Ask() => new(game.Bob, [lure], CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects),
            game.Services.Effects);

        var without = Ask();
        Assert.Equal(0, without.RequirementsToObey);
        Assert.Empty(without.Default.Blockers);
        Assert.Null(without.Check(BlockPlan.None));
        Assert.NotNull(without.Check(new BlockPlan([new(restricted, lure), new(free, lure)])));

        Put(game, game.Bob, "Vampire Nighthawk");
        var with = Ask();
        Assert.Equal(3, with.RequirementsToObey);
        Assert.NotNull(with.Check(BlockPlan.None));
        Assert.Null(with.Check(with.Default));
        Assert.Contains(with.Default.Blockers, d => ReferenceEquals(d.Blocker, restricted));
    }

    // CR 509.1h, 704.3: the two that enable each other die in the same combat damage event. The block stands to the end of
    // combat, nothing reads a board with one of them gone, and the next offer finds neither.
    [Fact]
    public async Task TwoCreaturesThatMattersToTheConditionDieInTheSameCombatDamage()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var first = Table.Of(game).Put("Craw Wurm");
        var second = Table.Of(game).Put("Craw Wurm");
        var brawler = Put(game, game.Bob, "Felhide Brawler");
        var minotaur = Put(game, game.Bob, "Hurloon Minotaur");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(brawler, first), new(minotaur, second)]));
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, brawler.Zone);
        Assert.Equal(ZoneType.Graveyard, minotaur.Zone);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(0, Rules(game, brawler));
        var next = Put(game, game.Bob, "Felhide Brawler");
        Assert.False(CanBlock(game, next, first), "the Minotaur and the other Brawler are gone");
    }

    [Fact]
    public void AnAttackOfferReadsAnotherOnceAndChecksRestrictionsBeforeRequirements()
    {
        using var game = new TestGame();
        var fx = game.Services.Effects;
        var giant = Put(game, game.Alice, "Blind-Spot Giant");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var noOther = !ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Giant) & ObjectFilter.Other);
        Forbid(game, bears, noOther, CombatRestriction.CannotAttack);
        fx.Register(AbilityEffects.Grant(giant, "AttacksEachCombat"));
        fx.Register(AbilityEffects.Grant(bears, "AttacksEachCombat"));

        Assert.Equal(1, Reads(game, () => Assert.Equal([bears], CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, fx))));
        // A judge given both candidates must still apply CR 508.1c before maximizing under CR 508.1d.
        var request = new AttackRequest(game.Alice, [giant, bears], game.Players, fx, game.Services.AttackRestrictions);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.NotNull(request.Check(new CombatPlan([new(giant, game.Bob)])));
        Assert.Null(request.Check(new CombatPlan([new(bears, game.Bob)])));
        Assert.Equal(bears, Assert.Single(request.Repair(CombatPlan.None).Attackers).Attacker);

        Put(game, game.Alice, "Hill Giant");
        Assert.Equal(2, request.RequirementsToObey);
        Assert.Equal(2, request.Repair(CombatPlan.None).Attackers.Count);
    }

    [Fact]
    public void SharedCountsRespectEachThresholdAndShortCircuitLikeASingleCheck()
    {
        using var game = new TestGame();
        var fx = game.Services.Effects;
        var attacker = Put(game, game.Alice, "Grizzly Bears");
        var one = Put(game, game.Bob, "Memnite");
        var two = Put(game, game.Bob, "Memnite");
        var artifact = ObjectFilter.Is(CardType.Artifact);
        var twoOrMore = ObjectFilter.YouControlAtLeast(2, artifact);
        var threeOrMore = ObjectFilter.YouControlAtLeast(3, artifact);
        Forbid(game, one, twoOrMore & !threeOrMore, CombatRestriction.CannotBlock);
        Forbid(game, two, threeOrMore | !twoOrMore, CombatRestriction.CannotBlock);
        void Compare(Permanent expected)
        {
            Assert.Equal(2, Reads(game, () => Assert.Equal([expected],
                CombatDeclarationRules.LegalBlocks([attacker], [one, two], fx).Keys)));
            foreach (var blocker in new[] { one, two })
                Assert.Equal(blocker == expected, BlockLegality.CanBlock(blocker, attacker, fx));
        }
        Compare(two);
        Put(game, game.Bob, "Memnite");
        Compare(one);
    }

    // CR 800.4a, 509.1b. An owner leaving during a choice takes the Vampire that the defender controls.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheResumedBlockOfferRecountsTheDefendersPermanents(int seats)
    {
        var alice = new Seat(Battlefield: ["Hill Giant"]);
        var bob = new Seat(Battlefield: ["Mindless Null", "Grizzly Bears"]);
        var carol = new Seat(Battlefield: ["Vampire Nighthawk"]);
        var table = seats == 3 ? LiveTable.Create(alice, bob, carol) : LiveTable.Create(alice, bob, carol, new Seat());
        using var facade = table.Facade;
        var vampire = (Permanent)table.In(table.Carol, ZoneType.Battlefield, "Vampire Nighthawk");
        var restricted = table.In(table.Bob, ZoneType.Battlefield, "Mindless Null").InstanceId;
        var free = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId;
        facade.Game.Services.Effects.Register(ControlEffects.Gain(vampire, table.Bob));
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Hill Giant").InstanceId);
        Task? departure = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.PlayerId != table.Bob.Id || prompt.BlockOptions is null) return false;
            departure = facade.ConcedeAsync(table.Carol.Id);
            return true;
        };

        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        var offers = table.Prompts.Where(p => p.PlayerId == table.Bob.Id && p.BlockOptions is not null).ToArray();
        Assert.Contains(offers.First().BlockOptions!, o => o.BlockerId == restricted);
        Assert.Equal(free, Assert.Single(offers.Last().BlockOptions!).BlockerId);
    }

    [Fact]
    public void AnotherCreaturesPowerIsReadAfterTheLayersAtEachDeclaration()
    {
        using var game = new TestGame();
        var cat = Put(game, game.Alice, "Tiger-Dillo");
        var giant = Put(game, game.Alice, "Hill Giant");
        var foe = Put(game, game.Bob, "Grizzly Bears");
        Assert.False(CanAttack(game, cat));
        Assert.False(CanBlock(game, cat, foe));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(giant, 1, 0));
        Assert.True(CanAttack(game, cat));
        Assert.True(CanBlock(game, cat, foe));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(giant, -1, 0));
        Assert.False(CanAttack(game, cat));
        Assert.False(CanBlock(game, cat, foe));
    }
}
