using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"{cost}: [one object] can't be blocked / block / attack or block this turn", in real games (CR 508.1c, 509.1b, 611.2a,
/// 611.2c, 514.2, 608.2b, 400.7, 613.11). Each case asks what the block offer says, what the judge says of a hostile
/// declaration and what the bot's default proposes.</summary>
public sealed class CombatRestrictionThisTurnInAGameTests
{
    private static Permanent Put(TestGame game, string name, Player? player = null) =>
        player is null ? Table.Of(game).Put(name) : CombatKeywordLinesInAGameTests.Other(game, player, name);

    private static ActivatedAbility Ability(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Where(a => a.Label?.Contains(" this turn", StringComparison.Ordinal) == true)
            .Should().ContainSingle($"{source.Name} has one activation this family reads").Subject;

    /// <summary>A game with libraries, for the tests that run a whole turn: its draw step needs a card (CR 704.5b).</summary>
    private static TestGame WithLibraries() => Table.New(Variant.Plain, ScenarioKit.Library);

    private static async Task Activate(TestGame game, Permanent source, string mana, params object[] targets)
    {
        var controller = source.Controller!;
        game.AddMana(controller, mana);
        (await game.ActivateAsync(controller, Ability(source), targets)).Should().BeTrue($"{source.Name} is activated");
    }

    private static async Task ActivateAndResolve(TestGame game, Permanent source, string mana, params object[] targets)
    {
        await Activate(game, source, mana, targets);
        await game.ResolveAsync();
    }

    /// <summary>What the offer, the hostile declaration and the bot's default all say of one blocker and one attacker.</summary>
    private static bool Offered(TestGame game, Permanent blocker, Permanent attacker)
    {
        var effects = game.Services.Effects;
        var defender = blocker.Controller!;
        var request = new BlockRequest(defender, [attacker], CombatDeclarationRules.EligibleBlockers(defender, effects),
            effects, game.Services.AttackRestrictions);
        var hostile = request.Check(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));
        var offered = request.Eligible.Contains(blocker) && hostile is null;
        BlockLegality.CanBlock(blocker, attacker, out _, effects).Should().Be(offered);
        var bot = request.Repair(HeuristicBotAgent.ProposeBlocks(
            new GameContext(defender, game.Players, attacker.Controller!, 1, StepStateType.DeclareBlockers, game.Services.Stack),
            [attacker], request.Eligible));
        bot.Blockers.Should().OnlyContain(d => !ReferenceEquals(d.Blocker, blocker) || offered, "the bot's default obeys the restriction");
        return offered;
    }

    // ── Plan tests 1 to 3: the principal cases. ──────────────────────────

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.DeclareBlockers))]
    public async Task CraftyPathmage_MakesItsTargetUnblockable()
    {
        using var game = WithLibraries();
        var mage = Put(game, "Crafty Pathmage");
        var bears = Put(game, "Grizzly Bears");
        var wall = Put(game, "Grizzly Bears", game.Bob);
        Offered(game, wall, bears).Should().BeTrue();

        await ActivateAndResolve(game, mage, "", bears);

        Offered(game, wall, bears).Should().BeFalse("CR 509.1b: it can't be blocked");
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [bears], (wall, bears));
        fought.Blocked(wall, bears).Should().BeFalse();
        fought.DealtBy(bears, game.Bob).Should().Be(2);
    }

    [Fact]
    public async Task HallMonitor_StopsOnlyItsTargetFromBlocking()
    {
        using var game = new TestGame();
        var monitor = Put(game, "Hall Monitor");
        var bears = Put(game, "Grizzly Bears");
        var one = Put(game, "Grizzly Bears", game.Bob);
        var other = Put(game, "Hill Giant", game.Bob);

        await ActivateAndResolve(game, monitor, "RC", one);

        Offered(game, one, bears).Should().BeFalse("CR 509.1b: it can't block");
        Offered(game, other, bears).Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThundersongTrumpeter_StopsItsTargetAttackingAndBlocking(bool onTheActivePlayers)
    {
        using var game = new TestGame();
        var trumpeter = Put(game, "Thundersong Trumpeter");
        var target = onTheActivePlayers ? Put(game, "Grizzly Bears") : Put(game, "Grizzly Bears", game.Bob);

        await ActivateAndResolve(game, trumpeter, "", target);

        var effects = game.Services.Effects;
        effects.HasRestriction(target, CombatRestriction.CannotAttack).Should().BeTrue();
        effects.HasRestriction(target, CombatRestriction.CannotBlock).Should().BeTrue();
        BlockLegality.CanAttack(target, out _, effects).Should().BeFalse("CR 508.1c");
        var attacker = onTheActivePlayers ? Put(game, "Hill Giant", game.Bob) : Put(game, "Hill Giant");
        Offered(game, target, attacker).Should().BeFalse("CR 509.1b");
    }

    // ── Plan tests 4 to 12: what the effect outlasts and what ends it. ───

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APowerLimitIsCheckedAsTheAbilityResolves(bool grownBeforeResolution)
    {
        using var game = new TestGame();
        var mage = Put(game, "Crafty Pathmage");
        var bears = Put(game, "Grizzly Bears");
        var wall = Put(game, "Hill Giant", game.Bob);
        await Activate(game, mage, "", bears);
        void Grow() => game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bears, 1, 0));
        if (grownBeforeResolution) Grow();
        await game.ResolveAsync();
        if (!grownBeforeResolution) Grow();
        bears.GetEffectivePower().Should().Be(3);

        // CR 608.2b: the target is illegal at resolution when its power is 3. CR 611.2c: growing later changes nothing.
        Offered(game, wall, bears).Should().Be(grownBeforeResolution);
    }

    [Theory]
    [InlineData("Passwall Adept", "UCC", true)]
    [InlineData("Hall Monitor", "RC", false)]
    public async Task AnObjectThatLeavesAndReturnsIsANewObject(string name, string mana, bool isAttacker)
    {
        using var game = new TestGame();
        var source = Put(game, name);
        var attacker = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);
        var target = isAttacker ? attacker : blocker;
        await ActivateAndResolve(game, source, mana, target);
        Offered(game, blocker, attacker).Should().BeFalse();

        ScenarioKit.Leave(game, target, ZoneType.Exile);
        game.Enter(target.Owner!, target);
        target.ClearSummoningSickness();

        Offered(game, blocker, attacker).Should().BeTrue("CR 400.7: the returned card is a new object");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AControlChangeLeavesTheRestrictionOnTheObject(bool towardsTheActivator)
    {
        using var game = new TestGame();
        var trumpeter = Put(game, "Thundersong Trumpeter");
        var target = towardsTheActivator ? Put(game, "Grizzly Bears", game.Bob) : Put(game, "Grizzly Bears");
        await ActivateAndResolve(game, trumpeter, "", target);

        var taker = towardsTheActivator ? game.Alice : game.Bob;
        game.Services.Effects.Register(ControlEffects.Gain(target, taker));
        target.Controller.Should().BeSameAs(taker);

        game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock).Should().BeTrue("CR 611.2c");
        game.Services.Effects.HasRestriction(target, CombatRestriction.CannotAttack).Should().BeTrue("CR 611.2c");
        var attacker = towardsTheActivator ? Put(game, "Hill Giant", game.Bob) : Put(game, "Hill Giant");
        Offered(game, target, attacker).Should().BeFalse();
    }

    [Fact]
    public async Task LosingAllAbilitiesDoesNotEndTheRestriction()
    {
        using var game = new TestGame();
        var adept = Put(game, "Passwall Adept");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);
        await ActivateAndResolve(game, adept, "UCC", bears);

        game.Services.Effects.Register(AbilityEffects.LoseAll(bears));

        Offered(game, blocker, bears).Should().BeFalse("CR 613.11: a rule, not an ability");
    }

    [Fact]
    public async Task ABlockAlreadyDeclaredStands()
    {
        using var game = WithLibraries();
        var adept = Put(game, "Passwall Adept");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);
        var activated = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            activated = true;
            game.AddMana(game.Alice, "UCC");
            return new PriorityAction.ActivateAbility(Ability(adept), []);
        });
        game.Script(game.Alice).QueueTargets([bears]);

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [bears], (blocker, bears));

        activated.Should().BeTrue("the ability resolved after blocks");
        fought.Blocked(blocker, bears).Should().BeTrue("CR 509.1h: a block already declared stands");
        fought.DealtBy(bears, game.Bob).Should().Be(0);
        fought.DealtBy(blocker, bears).Should().Be(3);
    }

    [Fact]
    public async Task ABlockStandsButTheRestrictionAppliesInTheAdditionalCombat()
    {
        using var game = WithLibraries();
        var adept = Put(game, "Passwall Adept");
        var first = Put(game, "Serra Angel");
        var second = Put(game, "Serra Angel");
        var wall = Put(game, "Wall of Denial", game.Bob);
        await ActivateAndResolve(game, adept, "UCC", first);

        // Both Angels have vigilance. Only the second can be blocked in the first combat.
        var script = game.Script(game.Alice);
        var attacks = new CombatPlan([new AttackerDeclaration(first, game.Bob), new AttackerDeclaration(second, game.Bob)]);
        script.QueueAttackers(attacks);
        script.QueueAttackers(attacks);
        var checkedSecondCombat = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                checkedSecondCombat = true;
                Offered(game, wall, first).Should().BeFalse("CR 611.2a");
                Offered(game, wall, second).Should().BeFalse("CR 509.1b");
                return PriorityAction.Pass;
            });
            game.AddMana(game.Alice, "UCC");
            return new PriorityAction.ActivateAbility(Ability(adept), []);
        });
        script.QueueTargets([second]);

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [], (wall, second));

        checkedSecondCombat.Should().BeTrue();
        fought.Attacks.Should().HaveCount(4);
        fought.Blocks.Should().ContainSingle();
        fought.DealtBy(second, wall).Should().Be(4, "the first block stands under CR 509.1h");
        fought.DealtBy(first, game.Bob).Should().Be(8);
        fought.DealtBy(second, game.Bob).Should().Be(4);
        Offered(game, wall, first).Should().BeTrue("CR 514.2");
        Offered(game, wall, second).Should().BeTrue("CR 514.2");
    }

    [Fact]
    public async Task TheRestrictionLastsThroughTheEndStepAndEndsInCleanup()
    {
        using var game = WithLibraries();
        var adept = Put(game, "Passwall Adept");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);
        await ActivateAndResolve(game, adept, "UCC", bears);

        await game.BeginStepAsync(StepStateType.End);
        Offered(game, blocker, bears).Should().BeFalse("CR 514.2: the effect lasts until cleanup");
        await game.RunTurnAsync(game.Bob);
        Offered(game, blocker, bears).Should().BeTrue("CR 514.2: the effect ended in cleanup");
    }

    // ── Plan tests 13 to 17: seats, concessions and the source leaving. ──

    [Fact]
    public async Task AtThreeSeats_TheRestrictionDoesNotDependOnWhoAttacksWhom()
    {
        using var game = new TestGame(carol: new());
        var adept = Put(game, "Passwall Adept");
        var bears = Put(game, "Grizzly Bears");
        var carols = Put(game, "Grizzly Bears", game.Carol);
        var bobs = Put(game, "Hill Giant", game.Bob);
        game.SetTurn(game.Alice);
        await ActivateAndResolve(game, adept, "UCC", carols);

        Offered(game, bobs, carols).Should().BeFalse("CR 509.1b: Carol's creature attacks Bob");
        Offered(game, bobs, bears).Should().BeTrue();
    }

    [Fact]
    public async Task TheActivatorConcedingAfterResolutionLeavesTheRestriction()
    {
        using var game = new TestGame(carol: new());
        var adept = Put(game, "Passwall Adept");
        var carols = Put(game, "Grizzly Bears", game.Carol);
        var bobs = Put(game, "Hill Giant", game.Bob);
        await ActivateAndResolve(game, adept, "UCC", carols);

        var leaving = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await leaving.WaitAsync(HangGuard.Bound);

        game.Alice.HasLost.Should().BeTrue();
        Offered(game, bobs, carols).Should().BeFalse("CR 800.4a ends nothing but what the leaver owns or controls; CR 611.2a");
    }

    [Fact]
    public async Task TheActivatorConcedingWithTheAbilityOnTheStackEndsIt()
    {
        using var game = new TestGame(carol: new());
        var adept = Put(game, "Passwall Adept");
        var carols = Put(game, "Grizzly Bears", game.Carol);
        var bobs = Put(game, "Hill Giant", game.Bob);
        await Activate(game, adept, "UCC", carols);

        var leaving = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await leaving.WaitAsync(HangGuard.Bound);

        game.Alice.HasLost.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        Offered(game, bobs, carols).Should().BeTrue("CR 800.4a: the ability left with its controller");
    }

    [Fact]
    public async Task TheTargetsControllerConcedingBeforeResolutionDoesNothingAndRaisesNoFault()
    {
        using var game = new TestGame(carol: new());
        var adept = Put(game, "Passwall Adept");
        var carols = Put(game, "Grizzly Bears", game.Carol);
        await Activate(game, adept, "UCC", carols);

        var leaving = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await leaving.WaitAsync(HangGuard.Bound);

        game.Carol.HasLost.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        game.Services.Effects.RegisteredEffects.Should().BeEmpty("CR 608.2b: nothing is restricted");
    }

    [Fact]
    public async Task TheSourceSacrificedAsACostStillRestrictsTheTarget()
    {
        using var game = new TestGame();
        var mage = Put(game, "Cephalid Pathmage");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);

        await ActivateAndResolve(game, mage, "", bears);

        mage.Zone.Should().Be(ZoneType.Graveyard);
        Offered(game, blocker, bears).Should().BeFalse("CR 113.7a");
    }

    // ── Plan tests 18 and 19: copies. ────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyOfTheSourceAndAControlChangedSourceActivate(bool copy)
    {
        using var game = new TestGame();
        var mage = Put(game, "Crafty Pathmage");
        var bears = Put(game, "Grizzly Bears", game.Bob);
        var blocker = Put(game, "Hill Giant", game.Alice);
        Permanent used = mage;
        if (copy)
            used = TokenFactory.CreateCopies(mage, game.Bob, 1, game.Services.Zones).Single();
        else
            game.Services.Effects.Register(ControlEffects.Gain(mage, game.Bob));
        used.ClearSummoningSickness();
        used.Controller.Should().BeSameAs(game.Bob);

        await ActivateAndResolve(game, used, "", bears);

        Offered(game, blocker, bears).Should().BeFalse("CR 707.2: it works for its controller");
    }

    [Fact]
    public async Task ACopyOfTheRestrictedCreatureIsNotRestricted()
    {
        using var game = new TestGame();
        var adept = Put(game, "Passwall Adept");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);
        await ActivateAndResolve(game, adept, "UCC", bears);

        var copy = TokenFactory.CreateCopies(bears, game.Alice, 1, game.Services.Zones).Single();
        copy.ClearSummoningSickness();

        Offered(game, blocker, copy).Should().BeTrue("CR 707.2: an effect on the original is not copied");
        Offered(game, blocker, bears).Should().BeFalse();
    }

    // ── Other subjects of the slice. ─────────────────────────────────────

    [Fact]
    public async Task ManaclesOfDecayStopsTheEnchantedCreatureBlocking()
    {
        using var game = new TestGame();
        var bears = Put(game, "Grizzly Bears", game.Bob);
        var attacker = Put(game, "Hill Giant");
        var manacles = game.Enter(game.Alice, "Manacles of Decay");
        manacles.Should().BeAssignableTo<Permanent>();
        ((Permanent)manacles).AttachTo(bears);

        await ActivateAndResolve(game, (Permanent)manacles, "R");

        Offered(game, bears, attacker).Should().BeFalse("CR 303.4: the enchanted creature");
    }

    [Fact]
    public async Task TigerSharkMakesItselfUnblockable()
    {
        using var game = new TestGame();
        var shark = Put(game, "Tiger Shark, Abyssal Hunter");
        var blocker = Put(game, "Hill Giant", game.Bob);

        await ActivateAndResolve(game, shark, "UCCCC");

        Offered(game, blocker, shark).Should().BeFalse();
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task APluralSubtypeListTargetsOnlyThoseSubtypes()
    {
        using var game = new TestGame();
        var corsairs = Put(game, "Corsairs of Umbar");
        var goblin = Put(game, "Raging Goblin");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);
        game.AddMana(game.Alice, "UCC");

        (await game.ActivateAsync(game.Alice, Ability(corsairs), bears)).Should().BeFalse("CR 115.1: a Bear is not a Goblin, Orc or Pirate");
        (await game.ActivateAsync(game.Alice, Ability(corsairs), goblin)).Should().BeTrue();
        await game.ResolveAsync();

        Offered(game, blocker, goblin).Should().BeFalse();
    }

    [Fact]
    public async Task KeyToTheCityMayChooseNoTarget()
    {
        using var game = new TestGame();
        var key = Put(game, "Key to the City");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);
        game.Place(game.Alice, "Forest", ZoneType.Hand);

        game.Script(game.Alice).QueueTargets([]);

        await ActivateAndResolve(game, key, "");

        game.Services.Stack.Count.Should().Be(0);
        Offered(game, blocker, bears).Should().BeTrue("CR 115.1d: no target was chosen");
    }

    // The three lands had hand-written factories: without them the binders bind every printed ability.
    [Theory]
    [InlineData("Rogue's Passage", 1)]
    [InlineData("Escape Tunnel", 2)]
    [InlineData("Sandstorm Verge", 1)]
    public void ALandWithoutAFactoryKeepsEveryPrintedAbility(string name, int nonManaAndSearchAbilities)
    {
        using var game = new TestGame();
        var land = Put(game, name);
        land.Abilities.OfType<ActivatedAbility>().Should().HaveCount(nonManaAndSearchAbilities);
        land.Abilities.OfType<ManaAbility>().Should().HaveCount(name == "Escape Tunnel" ? 0 : 1);
    }

    [Fact]
    public async Task RoguesPassageMakesItsTargetUnblockable()
    {
        using var game = new TestGame();
        var passage = Put(game, "Rogue's Passage");
        var bears = Put(game, "Grizzly Bears");
        var blocker = Put(game, "Hill Giant", game.Bob);

        await ActivateAndResolve(game, passage, "CCCC", bears);

        Offered(game, blocker, bears).Should().BeFalse();
        passage.IsTapped.Should().BeTrue();
    }

    // ── Plan test 39. ────────────────────────────────────────────────────

    [Fact]
    public async Task ACreatureRequiredToBlockButRestrictedDoesNotBlock()
    {
        using var game = WithLibraries();
        var monitor = Put(game, "Hall Monitor");
        var bears = Put(game, "Grizzly Bears");
        bears.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", bears, game.Alice));
        var blocker = Put(game, "Hill Giant", game.Bob);
        await ActivateAndResolve(game, monitor, "RC", blocker);

        Offered(game, blocker, bears).Should().BeFalse("CR 509.1c: a requirement never overrides a restriction");
        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [bears]);
        fought.Blocks.Should().BeEmpty();
        fought.Refused.Should().BeEmpty("declaring no block obeys every requirement it can (CR 509.1c)");
    }
}
