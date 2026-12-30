using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5757 (step 1 of #4353) — Territorial Kavu in real games: "Whenever this
/// creature attacks, choose one — Discard a card. If you do, draw a card. /
/// Exile up to one target card from a graveyard." The mode and the target are
/// chosen as the trigger is put on the stack (CR 603.3c-d, 115.1b), and the
/// target is checked again as it resolves (CR 608.2b). No card in a graveyard
/// has hexproof or protection (CR 702.11b, 702.16b speak of permanents and
/// players), so neither is reachable here.
/// </summary>
public sealed class TerritorialKavuInAGameTests
{
    private const string Kavu = "Territorial Kavu";

    /// <summary>The printed modes, by the index a player answers with.</summary>
    private const int LootMode = 0, ExileMode = 1;

    private static TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Wastes", 10)]);

    /// <summary>A Kavu already on <paramref name="player"/>'s battlefield, 3/3 from three land types.</summary>
    private static Permanent KavuOf(TestGame game, Player player)
    {
        foreach (var land in new[] { "Forest", "Mountain", "Plains" }) game.Place(player, land);
        return (Permanent)game.Place(player, Kavu);
    }

    private static void Attacks(TestGame game, Player attacker, Player defender, params Permanent[] attackers) =>
        game.Script(attacker).QueueAttackers(
            new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, defender))]));

    private static void Choose(TestGame game, Player player, int mode, params object[] targets)
    {
        game.Script(player).QueueMode(mode);
        if (mode == ExileMode) game.Script(player).QueueTargets(targets);
    }

    /// <summary>A trigger as it waits on the stack; its choices are dropped once it has resolved.</summary>
    private sealed record Waiting(Player Controller, IReadOnlyList<int>? Modes);

    /// <summary>
    /// The attack triggers on the stack at <paramref name="attacker"/>'s first
    /// priority in the declare attackers step, after which
    /// <paramref name="meanwhile"/> happens, before any of them resolves.
    /// </summary>
    private static List<Waiting> OnTheStack(TestGame game, Player attacker, Action? meanwhile = null)
    {
        var seen = new List<Waiting>();
        game.Script(attacker).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            foreach (var waiting in game.Services.Stack.GetAll())
                if (StackEntry.Unwrap(waiting) is TriggeredAbility trigger)
                    seen.Add(new Waiting(trigger.Controller, trigger.ModeOfEntry(waiting.Id)?.Choice.ToList()));
            meanwhile?.Invoke();
            return PriorityAction.Pass;
        });
        return seen;
    }

    private static void ShouldHaveChosen(List<Waiting> onStack, int mode) =>
        onStack.Should().ContainSingle("one attack trigger")
            .Which.Modes.Should().Equal([mode], "CR 603.3c — the mode is chosen as it is put on the stack");

    private static void Move(TestGame game, ICard card, ZoneType to) =>
        game.Services.Zones.MoveCard(card, card.Zone, to, card.Owner);

    private static List<ICard> Exiled(List<CardMovedEvent> moves) =>
        [.. moves.Where(m => m.ToZone == ZoneType.Exile).Select(m => m.Card)];

    // ── Mode 2: exile up to one target card from a graveyard ────────────

    [Fact]
    [Validates(Kavu, 2, 2)]
    public async Task Rule115_1b_CastAndAttacking_ExilesTheTargetCardInTheOpponentsGraveyard()
    {
        using var game = new TestGame(Seat(), Seat());
        foreach (var land in new[] { "Forest", "Mountain", "Plains" }) game.Place(game.Alice, land);
        var card = game.Place(game.Alice, Kavu, ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "RG");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue("every line of it is supported");
        await game.ResolveAsync();

        var kavu = (Creature)card;
        kavu.Zone.Should().Be(ZoneType.Battlefield);
        kavu.ManaCost.Should().Be("{R}{G}");
        kavu.HasSubtype(CardSubtype.Kavu).Should().BeTrue();
        (kavu.GetEffectivePower(), kavu.GetEffectiveToughness()).Should().Be((3, 3));

        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode, theirs);
        var onStack = OnTheStack(game, game.Alice);

        await game.RunTurnAsync(game.Alice, turn: 3);

        ShouldHaveChosen(onStack, ExileMode);
        theirs.Zone.Should().Be(ZoneType.Exile);
        game.Bob.LifeTotal.Should().Be(17);
    }

    [Fact]
    [Validates(Kavu, 2, 2)]
    public async Task Rule115_4_TheTargetMayBeACardInItsControllersOwnGraveyard()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        var mine = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode, mine);
        var onStack = OnTheStack(game, game.Alice);

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().BeEquivalentTo(new object[] { mine, theirs }, "a card from a graveyard: any");
        mine.Zone.Should().Be(ZoneType.Exile);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [Validates(Kavu, 2, 2)]
    public async Task Rule601_2c_UpToOneTarget_NoneMayBeChosen_AndNothingMoves()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        var mine = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode);
        var onStack = OnTheStack(game, game.Alice);
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        var request = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Subject;
        (request.MinTargets, request.MaxTargets).Should().Be((0, 1));
        Exiled(moves).Should().BeEmpty();
        mine.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle("the draw step's card; nothing was discarded");
    }

    [Fact]
    [Validates(Kavu, 2, 2)]
    public async Task Rule700_2a_TheExileModeMayBeChosenWithEveryGraveyardEmpty()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode);
        var onStack = OnTheStack(game, game.Alice);
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        game.Script(game.Alice).ActionsReversed.Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        Exiled(moves).Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle("the draw step's card; nothing was discarded");
    }

    [Fact]
    public async Task Rule608_2b_ATargetThatLeftTheGraveyardIsNotExiled()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode, theirs);
        var onStack = OnTheStack(game, game.Alice, () => Move(game, theirs, ZoneType.Hand));
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        Exiled(moves).Should().BeEmpty();
        theirs.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task Rule400_7_ATargetThatLeftAndCameBackIsANewObject_AndIsNotExiled()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode, theirs);
        var onStack = OnTheStack(game, game.Alice, () =>
        {
            Move(game, theirs, ZoneType.Hand);
            Move(game, theirs, ZoneType.Graveyard);
        });
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        Exiled(moves).Should().BeEmpty();
        theirs.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Rule608_2b_TwoKavusOnOneCard_ItIsExiledOnce()
    {
        using var game = new TestGame(Seat(), Seat());
        var first = KavuOf(game, game.Alice);
        var second = (Permanent)game.Place(game.Alice, Kavu);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, first, second);
        Choose(game, game.Alice, ExileMode, theirs);
        Choose(game, game.Alice, ExileMode, theirs);
        var onStack = OnTheStack(game, game.Alice);
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        onStack.Select(w => w.Modes).Should().BeEquivalentTo(new[] { new[] { ExileMode }, new[] { ExileMode } });
        Exiled(moves).Should().Equal(theirs);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5533")]
    public async Task Rule707_10_InAForkedGame_TheTriggerResolvesThere_AndNotInTheOriginal()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode, theirs);
        ZoneType? inFork = null, inGame = null;
        var onStack = OnTheStack(game, game.Alice, () =>
        {
            var fork = GameStateCloner.Clone(game.Game.Players, game.Services.Stack);
            var forked = (TriggeredAbility)StackEntry.Unwrap(fork.Stack!.Top!);
            var forkGame = fork.Players[0].Game!;
            using var scope = forkGame.EnterScope();
            var context = new Majik.Core.Game.GameContext(fork.Players[0], fork.Players, fork.Players[0], 2,
                StepStateType.DeclareAttackers, forkGame.Services.Stack);
            forked.ResolveAsync(new DeterministicBotAgent(), context).AsTask().GetAwaiter().GetResult();
            inFork = fork.CardMap[theirs.InstanceId].Zone;
            inGame = theirs.Zone;
        });

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        inFork.Should().Be(ZoneType.Exile);
        inGame.Should().Be(ZoneType.Graveyard);
    }

    // ── Mode 1: discard a card; if you do, draw a card ──────────────────

    [Fact]
    [Validates(Kavu, 2, 1)]
    public async Task Rule701_9a_TheLootModeDiscardsTheCardItsControllerChooses_ThenDraws()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        var kept = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var pitched = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, LootMode);
        game.Script(game.Alice).QueueFromHand(pitched);
        var onStack = OnTheStack(game, game.Alice);

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, LootMode);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty("only the chosen mode's targets are chosen");
        pitched.Zone.Should().Be(ZoneType.Graveyard);
        kept.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(3, "the Bears, the draw step's card and the new one");
        game.Alice.Zones.Library.GetCards().Should().HaveCount(8);
        theirs.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [Validates(Kavu, 2, 1)]
    public async Task Rule608_2c_WithNoCardToDiscard_NothingIsDrawn()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Wastes"]), Seat());
        var kavu = KavuOf(game, game.Alice);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, LootMode);
        // The one card drawn in the draw step leaves the hand: hand and library are empty.
        var onStack = OnTheStack(game, game.Alice,
            () => Move(game, game.Alice.Zones.Hand.GetCards().Single(), ZoneType.Exile));

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, LootMode);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
        game.Alice.HasLost.Should().BeFalse("no card was to be drawn from the empty library");
    }

    // ── The source leaving, control, copies ─────────────────────────────

    [Theory]
    [InlineData(LootMode)]
    [InlineData(ExileMode)]
    public async Task Rule113_7a_TheChosenModeStillHappensWhenKavuHasLeft(int mode)
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Alice);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, mode, theirs);
        var onStack = OnTheStack(game, game.Alice, () => Move(game, kavu, ZoneType.Graveyard));

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, mode);
        kavu.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Zone.Should().Be(mode == ExileMode ? ZoneType.Exile : ZoneType.Graveyard);
        game.Alice.Zones.Graveyard.GetCards().Should().HaveCount(mode == LootMode ? 2 : 1,
            "Kavu, and in the loot mode the discarded card");
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
    }

    [Fact]
    public async Task Rule109_5_AStolenKavusControllerChoosesAndDiscards()
    {
        using var game = new TestGame(Seat(), Seat());
        var kavu = KavuOf(game, game.Bob);
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Mountain");
        var conscripts = game.Place(game.Alice, "Zealous Conscripts", ZoneType.Hand);
        var pitched = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var bobs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([kavu]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain,
            _ => new PriorityAction.CastSpell(conscripts, []));
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, LootMode);
        game.Script(game.Alice).QueueFromHand(pitched);
        var onStack = OnTheStack(game, game.Alice);

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, LootMode);
        onStack.Single().Controller.Should().BeSameAs(game.Alice, "Alice controls the Kavu as it attacks");
        pitched.Zone.Should().Be(ZoneType.Graveyard, "\"discard a card\" is the ability's controller's");
        bobs.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task Rule707_2_ACopyOfKavuHasTheSameAttackTrigger_ForItsOwnController()
    {
        using var game = new TestGame(Seat(), Seat());
        var original = KavuOf(game, game.Alice);
        game.Place(game.Bob, "Forest");
        var alices = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var pitched = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Bob).QueueFromBattlefield(original);
        var image = (Permanent)await game.EnterAsync(game.Bob, "Phantasmal Image");
        Attacks(game, game.Bob, game.Alice, image);
        Choose(game, game.Bob, LootMode);
        game.Script(game.Bob).QueueFromHand(pitched);
        var onStack = OnTheStack(game, game.Bob);

        await game.RunTurnAsync(game.Bob);

        ShouldHaveChosen(onStack, LootMode);
        onStack.Single().Controller.Should().BeSameAs(game.Bob);
        pitched.Zone.Should().Be(ZoneType.Graveyard);
        alices.Zone.Should().Be(ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(19, "the copy's domain counts Bob's one land type");
    }

    // ── Three seats ─────────────────────────────────────────────────────

    [Fact]
    [Validates(Kavu, 2, 2)]
    public async Task Rule115_4_ThreeSeats_AttackingOneOpponentAndExilingTheOthersCard()
    {
        using var game = new TestGame(Seat(), Seat(), carol: Seat());
        var kavu = KavuOf(game, game.Alice);
        var carols = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode, carols);
        var onStack = OnTheStack(game, game.Alice);

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        carols.Zone.Should().Be(ZoneType.Exile);
        game.Bob.LifeTotal.Should().Be(17);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task Rule800_4a_TheTargetsOwnerLeavesBeforeResolution_NothingIsExiled()
    {
        using var game = new TestGame(Seat(), Seat(), carol: Seat());
        var kavu = KavuOf(game, game.Alice);
        var carols = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        Attacks(game, game.Alice, game.Bob, kavu);
        Choose(game, game.Alice, ExileMode, carols);
        var onStack = OnTheStack(game, game.Alice, () => _ = game.Game.ConcedeWhenNextChecked(game.Carol));
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        ShouldHaveChosen(onStack, ExileMode);
        game.Carol.HasLost.Should().BeTrue();
        Exiled(moves).Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Bob.LifeTotal.Should().Be(17);
    }

    // ── Through the facade, and in a player's game ──────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rule603_3d_TheSeatIsAskedTheModeAndUpToOneTarget(bool takeTheTarget)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: [Kavu, "Forest", "Mountain", "Plains"]),
            new Seat(Graveyard: ["Grizzly Bears"]));
        var kavu = t.In(t.Alice, ZoneType.Battlefield, Kavu);
        var theirs = t.In(t.Bob, ZoneType.Graveyard, "Grizzly Bears");
        t.Attack.Add(kavu.InstanceId);
        t.ModeAnswer = ExileMode;
        t.TargetAnswer = _ => new ChooseTargetsCommand(takeTheTarget ? [theirs.InstanceId] : Array.Empty<Guid>());

        await t.RunAsync(_ => null, maxTurns: 1);

        t.Problems.Should().BeEmpty();
        List<PromptDto> prompts;
        lock (t.Prompts) prompts = [.. t.Prompts];
        prompts.Should().ContainSingle(p => p.ExpectedKinds.Contains(nameof(ChooseModeCommand)))
            .Which.ModeOptions.Should().HaveCount(2);
        var asked = prompts.Should().ContainSingle(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))).Subject;
        (asked.TargetsView!.MinTargets, asked.TargetsView.MaxTargets).Should().Be((0, 1));
        asked.Candidates!.Select(c => c.InstanceId).Should().Equal(theirs.InstanceId);
        theirs.Zone.Should().Be(takeTheTarget ? ZoneType.Exile : ZoneType.Graveyard);
    }

    // No claim: a player's game casts Kavu only once its record is complete, so this
    // test cannot be one of those that complete it.
    [Fact]
    public async Task APlayersGameCastsKavuAndRunsItsAttackTrigger()
    {
        using var game = new TestGame(Seat(), Seat(), playersGame: true);
        foreach (var land in new[] { "Forest", "Mountain" }) game.Place(game.Alice, land);
        var card = game.Place(game.Alice, Kavu, ZoneType.Hand);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.AddMana(game.Alice, "RG");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        Attacks(game, game.Alice, game.Bob, (Permanent)card);
        Choose(game, game.Alice, ExileMode, theirs);

        await game.RunTurnAsync(game.Alice, turn: 3);

        theirs.Zone.Should().Be(ZoneType.Exile);
        game.Bob.LifeTotal.Should().Be(18);
    }

    // ── Domain ──────────────────────────────────────────────────────────

    [Fact]
    [Validates(Kavu, 1)]
    public async Task Rule604_3_ItsSizeIsItsControllersBasicLandTypes_InEveryZone()
    {
        using var game = new TestGame(Seat(), Seat());
        foreach (var land in new[] { "Forest", "Mountain", "Plains", "Forest" }) game.Place(game.Alice, land);
        foreach (var land in new[] { "Island", "Swamp" }) game.Place(game.Bob, land);
        var card = (Creature)game.Place(game.Alice, Kavu, ZoneType.Hand);
        (card.GetEffectivePower(), card.GetEffectiveToughness()).Should().Be((3, 3), "in hand too");
        game.AddMana(game.Alice, "RG");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        (card.GetEffectivePower(), card.GetEffectiveToughness()).Should().Be((3, 3), "Bob's lands do not count");
        var island = game.Enter(game.Alice, "Island");
        (card.GetEffectivePower(), card.GetEffectiveToughness()).Should().Be((4, 4));
        game.Leave(island, ZoneType.Graveyard);
        (card.GetEffectivePower(), card.GetEffectiveToughness()).Should().Be((3, 3));
    }
}
