using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Records = Majik.Core.Api.Tests.DeckValidation;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5830 — "doesn't untap during its controller's next untap step" holds
/// through that untap step and ends right after its untap (CR 502.3, 611.2b).
/// The restriction follows the permanent (CR 400.7: not a new object), so after
/// a change of control it applies to the new controller's untap step, and it
/// covers only that step. One made after a player's untap step (their upkeep)
/// waits for their next. Three seats, Alice → Bob → Carol.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class NextUntapStepInAGameTests : IDisposable
{
    private readonly TestGame _game = new(
        alice: new(Deck: [.. Enumerable.Repeat("Island", 20)]),
        bob: new(Deck: [.. Enumerable.Repeat("Island", 20)]),
        carol: new(Deck: [.. Enumerable.Repeat("Island", 20)]));

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose() => _game.Dispose();

    // ---- Frost Lynx (CR 502.3, 611.2b) ----

    [Fact]
    [Records.Validates("Frost Lynx", 1)]
    public async Task Rule502_3_FrostLynxHoldsItsTargetThroughItsControllersNextUntapStepOnly()
    {
        var bears = Creature(Bob);
        _game.SetTurn(Alice);

        await EnterWithTargetAsync(Alice, "Frost Lynx", bears);

        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue("it doesn't untap during Bob's next untap step");
        await TurnAsync(Carol, 3);
        await TurnAsync(Alice, 4);
        bears.IsTapped.Should().BeTrue("Bob has had no other untap step");
        await TurnAsync(Bob, 5);
        bears.IsTapped.Should().BeFalse("the step after the next one untaps it");
    }

    [Fact]
    [Records.Validates("Frost Lynx", 1)]
    public async Task Rule113_7a_FrostLynxDestroyedInResponseStillHoldsItsTarget()
    {
        var bears = Creature(Bob);
        var lynx = (Card)_game.Game.CreateCard(Alice, "Frost Lynx");
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        _game.Place(Bob, "Mountain");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueTargets([bears]);
        _game.Script(Bob).QueuePriority(new PriorityAction.CastSpell(bolt, []));
        _game.Script(Bob).QueueTargets([lynx]);

        await _game.EnterAsync(Alice, lynx);
        await _game.ResolveAsync();

        lynx.Zone.Should().Be(ZoneType.Graveyard, "the Bolt resolved above the trigger");
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 3);
        bears.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Frost Lynx", 1)]
    public async Task Rule707_2_ACloneOfFrostLynxHoldsItsTargetToo()
    {
        var lynx = (Permanent)_game.Place(Carol, "Frost Lynx");
        var bears = Creature(Bob);
        _game.SetTurn(Alice);
        var clone = (Permanent)_game.Place(Alice, "Clone", ZoneType.Hand);
        _game.Script(Alice).QueueFromPile(lynx);
        _game.Script(Alice).QueueTargets([bears]);
        _game.AddMana(Alice, "3U");

        (await _game.CastAsync(Alice, clone)).Should().BeTrue();
        await _game.ResolveAsync();

        clone.GetEffectiveName().Should().Be("Frost Lynx");
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 3);
        bears.IsTapped.Should().BeFalse();
    }

    // ---- the effect follows the permanent (Frost Breath ruling, CR 502.3) ----

    [Fact]
    [Records.Validates("Frost Lynx", 1)]
    public async Task Rule502_3_AControlChangeMovesTheRestrictionToTheNewControllersUntapStep()
    {
        var bears = Creature(Bob);
        _game.SetTurn(Alice);
        await EnterWithTargetAsync(Alice, "Frost Lynx", bears);
        GiveControl(bears, Alice);

        await TurnAsync(Bob, 2);
        await TurnAsync(Carol, 3);
        bears.IsTapped.Should().BeTrue("no untap step of its controller has happened");
        await TurnAsync(Alice, 4);
        bears.IsTapped.Should().BeTrue("Alice controls it now: hers is the next untap step");
        await TurnAsync(Alice, 7);
        bears.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Chilling Grasp", 1)]
    public async Task Rule514_2_ControlBorrowedUntilEndOfTurnLeavesTheRestrictionOnTheReturnedCreature()
    {
        var bears = Creature(Bob);
        _game.SetTurn(Alice);
        using (_game.Game.EnterScope())
            _game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(bears, Alice));
        await GraspAsync(bears);

        await _game.PlayOnAsync(Alice, turn: 1, lastTurn: 1);

        bears.Controller.Should().Be(Bob, "the control effect ended in cleanup");
        await TurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue("it holds in the untap step of its controller then, Bob");
        await TurnAsync(Alice, 4);
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 5);
        bears.IsTapped.Should().BeFalse();
    }

    // ---- Chilling Grasp ----

    [Fact]
    [Records.Validates("Chilling Grasp", 1)]
    public async Task Rule502_3_ChillingGraspEndsEachCreaturesRestrictionInItsOwnControllersStep()
    {
        var bobs = Creature(Bob);
        var carols = Creature(Carol);
        _game.SetTurn(Alice);

        await GraspAsync(bobs, carols);

        bobs.IsTapped.Should().BeTrue();
        carols.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 2);
        bobs.IsTapped.Should().BeTrue();
        carols.IsTapped.Should().BeTrue("Bob's untap step ends nothing of Carol's");
        await TurnAsync(Carol, 3);
        carols.IsTapped.Should().BeTrue("Carol's own next untap step");
        await TurnAsync(Bob, 5);
        bobs.IsTapped.Should().BeFalse();
        carols.IsTapped.Should().BeTrue("Carol has had no other untap step");
        await TurnAsync(Carol, 6);
        carols.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Chilling Grasp", 1)]
    public async Task Rule502_4_AnEffectMadeInItsControllersUpkeepWaitsForTheNextUntapStep()
    {
        var bears = Creature(Alice);
        for (var i = 0; i < 3; i++) _game.Place(Alice, "Island");
        var grasp = _game.Place(Alice, "Chilling Grasp", ZoneType.Hand);
        _game.SetTurn(Alice);
        await TurnAsync(Bob, 2);
        await TurnAsync(Carol, 3);
        _game.Script(Alice).QueueTargets([bears]);
        _game.Script(Alice).QueuePriorityAt(StepStateType.Upkeep, _ => new PriorityAction.CastSpell(grasp, []));

        await TurnAsync(Alice, 4);

        grasp.Zone.Should().Be(ZoneType.Graveyard);
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Alice, 7);
        bears.IsTapped.Should().BeTrue("turn 7's untap step is the next one after the upkeep it was made in");
        await TurnAsync(Alice, 10);
        bears.IsTapped.Should().BeFalse();
    }

    // ---- Wall of Frost ----

    [Fact]
    [Records.Validates("Wall of Frost", 2)]
    public async Task Rule502_3_WallOfFrostHoldsTheAttackerItBlockedThroughItsNextUntapStep()
    {
        var wall = (Permanent)_game.Place(Alice, "Wall of Frost");
        var bears = Creature(Bob);
        _game.SetTurn(Alice);
        _game.Script(Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, Alice)]));
        _game.Script(Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(wall, bears)]));

        await TurnAsync(Bob, 2);

        bears.IsTapped.Should().BeTrue("it attacked");
        await TurnAsync(Bob, 5);
        bears.IsTapped.Should().BeTrue("the block was after Bob's own untap step of that turn");
        await TurnAsync(Bob, 8);
        bears.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule400_7_AnAttackerThatLeftAndReturnedBeforeTheWallsTriggerResolvedIsNotHeld()
    {
        var wall = (Permanent)_game.Place(Alice, "Wall of Frost");
        var bears = Creature(Bob);
        _game.Place(Bob, "Plains");
        var cloudshift = _game.Place(Bob, "Cloudshift", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.Script(Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(bears, Alice)]));
        _game.Script(Alice).QueueBlockers(new BlockPlan([new BlockerDeclaration(wall, bears)]));
        _game.Script(Bob).QueueTargets([bears]);
        _game.Script(Bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ => new PriorityAction.CastSpell(cloudshift, []));

        await TurnAsync(Bob, 2);
        cloudshift.Zone.Should().Be(ZoneType.Graveyard);
        using (_game.Game.EnterScope()) Fx.Tap(bears, Bob);
        await TurnAsync(Bob, 5);

        bears.IsTapped.Should().BeFalse("the creature the Wall blocked is gone; this one is a new object");
    }

    // ---- extra turns (CR 500.7) ----

    [Fact]
    [Records.Validates("Frost Lynx", 1)]
    public async Task Rule500_7_AnotherPlayersExtraUntapStepDoesNotEndTheRestriction()
    {
        var bears = Creature(Bob);
        _game.SetTurn(Alice);
        await EnterWithTargetAsync(Alice, "Frost Lynx", bears);
        var steps = _game.Record<StepStartedEvent>();
        using (_game.Game.EnterScope()) _game.Services.ExtraTurns.EnqueueExtraTurn(Alice);

        await _game.PlayOnAsync(Alice, turn: 1, lastTurn: 2);

        steps.Should().Contain(s => s.StepType == StepStateType.Untap && ReferenceEquals(s.Player, Alice),
            "Alice took the extra turn");
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 3);
        bears.IsTapped.Should().BeTrue("this is Bob's first untap step since");
        await TurnAsync(Bob, 4);
        bears.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Frost Lynx", 1)]
    public async Task Rule500_7_ItsControllersExtraUntapStepIsTheNextOne()
    {
        var bears = Creature(Bob);
        _game.SetTurn(Alice);
        await EnterWithTargetAsync(Alice, "Frost Lynx", bears);
        var steps = _game.Record<StepStartedEvent>();
        using (_game.Game.EnterScope()) _game.Services.ExtraTurns.EnqueueExtraTurn(Bob);

        await _game.PlayOnAsync(Alice, turn: 1, lastTurn: 2);

        steps.Should().Contain(s => s.StepType == StepStateType.Untap && ReferenceEquals(s.Player, Bob),
            "Bob took the extra turn");
        bears.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 3);
        bears.IsTapped.Should().BeFalse();
    }

    // ---- a player leaves (CR 800.4a) ----

    [Fact]
    [Records.Validates("Frost Lynx", 1)]
    public async Task Rule800_4a_TheRestrictionFollowsTheCreatureBackWhenItsControllerLeaves()
    {
        var bears = Creature(Alice);
        _game.SetTurn(Bob, turn: 2);
        await EnterWithTargetAsync(Bob, "Frost Lynx", bears);
        _game.SetTurn(Carol, turn: 3);
        GiveControl(bears, Carol);

        var departure = _game.Game.ConcedeWhenNextChecked(Carol);
        await _game.ResolveAsync();
        await departure;

        bears.Controller.Should().Be(Alice);
        await TurnAsync(Alice, 4);
        bears.IsTapped.Should().BeTrue("Alice's next untap step");
        await TurnAsync(Alice, 6);
        bears.IsTapped.Should().BeFalse();
    }

    // ---- only its controller's untap step (CR 502.3) ----

    // The live build never attaches Endbringer's "untap during each other player's untap step".
    [Fact(Skip = "Blocked by Majik-Gaming/majik#4787")]
    public async Task Rule502_3_AnotherPlayersUntapStepStillUntapsEndbringer()
    {
        var endbringer = (Permanent)_game.Place(Bob, "Endbringer");
        _game.SetTurn(Alice);
        await EnterWithTargetAsync(Alice, "Frost Lynx", endbringer);

        await TurnAsync(Bob, 2);
        endbringer.IsTapped.Should().BeTrue("Bob's next untap step");
        await TurnAsync(Carol, 3);
        endbringer.IsTapped.Should().BeFalse("it untaps during each other player's untap step");
    }

    // ---- a new object (CR 400.7) ----

    [Fact]
    public async Task Rule400_7_ACreatureThatLeftAndReturnedIsNotHeld()
    {
        var bears = Creature(Bob);
        var cloudshift = _game.Place(Bob, "Cloudshift", ZoneType.Hand);
        _game.SetTurn(Alice);
        await EnterWithTargetAsync(Alice, "Frost Lynx", bears);
        _game.AddMana(Bob, "W");
        (await _game.CastAsync(Bob, cloudshift, bears)).Should().BeTrue();
        await _game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        using (_game.Game.EnterScope()) Fx.Tap(bears, Bob);

        await TurnAsync(Bob, 2);

        bears.IsTapped.Should().BeFalse("the returned permanent is a new object");
    }

    // ---- "that creature" after combat damage: the shared helper ----

    // The binder does not read "this creature" here, so no such trigger exists.
    [Fact(Skip = "Blocked by Majik-Gaming/majik#5870")]
    public async Task Rule502_3_KashiTribeEliteHoldsTheCreatureItDamagedAfterAControlChange()
    {
        var elite = (Permanent)_game.Place(Alice, "Kashi-Tribe Elite");
        var spider = (Permanent)_game.Place(Bob, "Giant Spider");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(elite, Bob)]));
        _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(spider, elite)]));

        await TurnAsync(Alice, 1);

        spider.IsTapped.Should().BeTrue();
        GiveControl(spider, Alice);
        await TurnAsync(Bob, 2);
        await TurnAsync(Alice, 4);
        spider.IsTapped.Should().BeTrue("Alice controls it: her next untap step");
        await TurnAsync(Alice, 7);
        spider.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Frostwalk Bastion", 3)]
    public async Task Rule502_3_FrostwalkBastionHoldsTheCreatureItDamagedThroughItsNextUntapStep()
    {
        var spider = await BastionDamagesASpiderAsync();

        await TurnAsync(Bob, 2);
        spider.IsTapped.Should().BeTrue("it doesn't untap during Bob's next untap step");
        await TurnAsync(Bob, 3);
        spider.IsTapped.Should().BeFalse();
    }

    [Fact]
    [Records.Validates("Frostwalk Bastion", 3)]
    public async Task Rule502_3_TheCreatureFrostwalkBastionDamagedIsHeldByItsNewController()
    {
        var spider = await BastionDamagesASpiderAsync();
        GiveControl(spider, Alice);

        await TurnAsync(Bob, 2);
        await TurnAsync(Alice, 4);
        spider.IsTapped.Should().BeTrue("Alice controls it: her next untap step");
        await TurnAsync(Alice, 7);
        spider.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule400_7_ACreatureThatLeftAndReturnedBeforeTheBastionsTriggerResolvedIsNotTapped()
    {
        _game.Place(Bob, "Plains");
        var cloudshift = _game.Place(Bob, "Cloudshift", ZoneType.Hand);
        var (spider, bastion) = ArrangeBastionAttack("Giant Spider");
        _game.Script(Bob).QueueTargets([spider[0]]);
        _game.Script(Bob).QueuePriorityAt(StepStateType.CombatDamage, _ => new PriorityAction.CastSpell(cloudshift, []));

        await TurnAsync(Alice, 1);

        cloudshift.Zone.Should().Be(ZoneType.Graveyard);
        spider[0].IsTapped.Should().BeFalse("the creature the Bastion damaged is gone; this one is a new object");
    }

    [Fact]
    public async Task Rule603_3_FrostwalkBastionHoldsEachOfTwoCreaturesItDamagedAtOnce()
    {
        var (blockers, _) = ArrangeBastionAttack("Giant Spider", "Giant Spider");
        _game.Script(Alice).QueueCombatDamage(1, 1);

        await TurnAsync(Alice, 1);
        await TurnAsync(Bob, 2);

        blockers.Should().OnlyContain(spider => spider.IsTapped, "each firing names its own creature");
    }

    // ---- exert names its controller's untap step (CR 701.43a) ----

    [Fact]
    public async Task Rule701_43a_AnExertedCreatureIsHeldInItsExertersNextUntapStepOnly()
    {
        var brawler = await AttackExertedAsync();

        await TurnAsync(Bob, 2);
        await TurnAsync(Alice, 4);
        brawler.IsTapped.Should().BeTrue("Alice's next untap step");
        await TurnAsync(Alice, 7);
        brawler.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule701_43a_AnExertedCreatureThatChangesControlUntapsInTheNewControllersStep()
    {
        var brawler = await AttackExertedAsync();
        GiveControl(brawler, Bob);

        await TurnAsync(Bob, 2);

        brawler.IsTapped.Should().BeFalse("exert names Alice's untap step, not Bob's");
    }

    // ---- Sleep ----

    [Fact]
    [Records.Validates("Sleep", 1)]
    public async Task Rule502_3_SleepHoldsThatPlayersCreaturesThroughTheirNextUntapStepOnly()
    {
        var bears = Creature(Bob);
        var giant = (Permanent)_game.Place(Bob, "Hill Giant");
        var carols = Creature(Carol);
        var sleep = _game.Place(Alice, "Sleep", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "2UU");
        (await _game.CastAsync(Alice, sleep, Bob)).Should().BeTrue();
        await _game.ResolveAsync();
        bears.IsTapped.Should().BeTrue();
        giant.IsTapped.Should().BeTrue();
        carols.IsTapped.Should().BeFalse();

        await TurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue();
        giant.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 5);
        bears.IsTapped.Should().BeFalse();
        giant.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule502_3_ASleepingCreatureStolenBeforeThatStepUntapsInItsNewControllers()
    {
        var bears = Creature(Bob);
        var giant = (Permanent)_game.Place(Bob, "Hill Giant");
        var sleep = _game.Place(Alice, "Sleep", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.AddMana(Alice, "2UU");
        (await _game.CastAsync(Alice, sleep, Bob)).Should().BeTrue();
        await _game.ResolveAsync();
        GiveControl(bears, Carol);

        await TurnAsync(Bob, 2);

        giant.IsTapped.Should().BeTrue("Bob's next untap step");
        bears.IsTapped.Should().BeTrue("Carol has had no untap step");
        await TurnAsync(Carol, 3);
        bears.IsTapped.Should().BeFalse("\"that player's next untap step\" is Bob's, not Carol's");
        giant.IsTapped.Should().BeTrue();
        await TurnAsync(Bob, 5);
        giant.IsTapped.Should().BeFalse();
    }

    // ---- the shared instruction from a spell, an ability and the source itself ----

    [Fact]
    public async Task Rule502_3_LeadGolemThatAttackedStaysTappedThroughItsNextUntapStep()
    {
        var golem = (Permanent)_game.Place(Alice, "Lead Golem");
        golem.ClearSummoningSickness();
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(golem, Bob)]));

        await TurnAsync(Alice, 1);

        golem.IsTapped.Should().BeTrue("it attacked");
        await TurnAsync(Alice, 4);
        golem.IsTapped.Should().BeTrue("its controller's next untap step");
        await TurnAsync(Alice, 7);
        golem.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule608_2b_FrostBreathWithOneTargetGoneStillHoldsTheOther()
    {
        var bobs = Creature(Bob);
        var carols = Creature(Carol);
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        _game.Place(Bob, "Mountain");
        var breath = _game.Place(Alice, "Frost Breath", ZoneType.Hand);
        _game.SetTurn(Alice);
        _game.Script(Bob).QueuePriority(new PriorityAction.CastSpell(bolt, []));
        _game.Script(Bob).QueueTargets([bobs]);
        _game.AddMana(Alice, "2U");

        _game.Script(Alice).QueueTargets([bobs, carols]);
        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(breath, []))).Should().BeTrue();
        await _game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Graveyard);
        carols.IsTapped.Should().BeTrue();
        await TurnAsync(Carol, 3);
        carols.IsTapped.Should().BeTrue("Carol's next untap step");
        await TurnAsync(Carol, 6);
        carols.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task Rule502_3_ElvishHunterHoldsItsTargetAfterTheHunterIsGone()
    {
        var hunter = (Permanent)_game.Place(Alice, "Elvish Hunter");
        hunter.ClearSummoningSickness();
        var bears = Creature(Bob);
        using (_game.Game.EnterScope()) Fx.Tap(bears, Bob);
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueTargets([bears]);
        _game.AddMana(Alice, "1G");

        (await _game.ActivateAsync(Alice, hunter.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await _game.ResolveAsync();
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        _game.Place(Bob, "Mountain");
        (await _game.CastAsync(Bob, bolt, hunter)).Should().BeTrue();
        await _game.ResolveAsync();
        hunter.Zone.Should().Be(ZoneType.Graveyard);

        await TurnAsync(Bob, 2);
        bears.IsTapped.Should().BeTrue("the effect does not need its source");
        await TurnAsync(Bob, 5);
        bears.IsTapped.Should().BeFalse();
    }

    // ---- helpers ----

    /// <summary>Alice's animated Frostwalk Bastion attacks Bob on turn 1 and
    /// damages the Giant Spider that blocks it.</summary>
    private async Task<Permanent> BastionDamagesASpiderAsync()
    {
        var (blockers, _) = ArrangeBastionAttack("Giant Spider");

        await TurnAsync(Alice, 1);

        var spider = blockers[0];
        spider.IsTapped.Should().BeTrue("the Bastion dealt combat damage to it");
        return spider;
    }

    /// <summary>Alice will animate Frostwalk Bastion and attack Bob on turn 1,
    /// and each of Bob's <paramref name="names"/> will block it.</summary>
    private (List<Permanent> Blockers, Permanent Bastion) ArrangeBastionAttack(params string[] names)
    {
        var bastion = (Permanent)_game.Place(Alice, "Frostwalk Bastion");
        var snow = _game.Place(Alice, "Snow-Covered Island");
        var island = _game.Place(Alice, "Island");
        var blockers = names.Select(name => (Permanent)_game.Place(Bob, name)).ToList();
        _game.SetTurn(Alice);
        // Not the Bastion's own mana: it attacks.
        _game.Script(Alice).QueueManaFrom(snow, island);
        _game.Script(Alice).QueuePriority(new PriorityAction.ActivateAbility(
            bastion.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility), []));
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(bastion, Bob)]));
        _game.Script(Bob).QueueBlockers(new BlockPlan([.. blockers.Select(b => new BlockerDeclaration(b, bastion))]));
        return (blockers, bastion);
    }

    private Permanent Creature(Player player) => (Permanent)_game.Place(player, "Grizzly Bears");

    private Task TurnAsync(Player player, int turn) => _game.RunTurnAsync(player, turn);

    private void GiveControl(Permanent permanent, Player to)
    {
        using var scope = _game.Game.EnterScope();
        _game.Services.Effects.Register(ControlEffects.Gain(permanent, to));
    }

    private async Task EnterWithTargetAsync(Player player, string name, Permanent target)
    {
        _game.Script(player).QueueTargets([target]);
        await _game.EnterAsync(player, name);
        await _game.ResolveAsync();
    }

    /// <summary>Alice casts Chilling Grasp on <paramref name="targets"/> and it resolves.</summary>
    private async Task GraspAsync(params Permanent[] targets)
    {
        var grasp = _game.Place(Alice, "Chilling Grasp", ZoneType.Hand);
        _game.AddMana(Alice, "2U");
        _game.Script(Alice).QueueTargets([.. targets]);
        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(grasp, []))).Should().BeTrue();
        await _game.ResolveAsync();
    }

    /// <summary>Alice's Hooded Brawler attacks on turn 1 and is exerted.</summary>
    private async Task<Permanent> AttackExertedAsync()
    {
        var brawler = (Permanent)_game.Place(Alice, "Hooded Brawler");
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(brawler, Bob)]));
        _game.Script(Alice).QueueYesNo(true);
        var actions = _game.Record<KeywordActionEvent>();
        await TurnAsync(Alice, 1);
        brawler.IsTapped.Should().BeTrue("it attacked");
        actions.Should().ContainSingle(a => a.Action == KeywordActionFamilies.Exert);
        return brawler;
    }
}
