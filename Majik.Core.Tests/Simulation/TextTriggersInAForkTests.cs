using System.Collections.Frozen;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6048, PR 4 — a line of a card's text that the Oracle text binder reads as "When/Whenever/At [event], [effect]" is
/// built again in a copy of the game from the line itself, for the copy's own bearer and seats
/// (<see cref="TriggerProgram.TextProgram"/>): a firing is carried while it waits for the stack (CR 603.3) and while it
/// is on it, with the identity, the controller and the targets it had (CR 113.7a, 603.3a, 603.3d, 400.7), its "you may"
/// question kept for the copy's seat to answer as it resolves (CR 603.5), and the copy shares nothing with the game it
/// was copied from (CR 603.2-603.4, 603.10). Nothing is replayed in the copy: no event, announcement or prompt, and no id,
/// replay slot or clock is taken from it. Each shape is played live and in a copy, a sibling and a copy of a copy, with
/// the stack supplied or not (as the bot's search does), waiting and stacked, on three seats.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TextTriggersInAForkTests
{
    private const string Fixture = "Text Bearer";

    private static TestSeat Seat() => new(Deck: ["Forest", "Island", "Swamp"]);

    private static TestGame Game() => new(alice: Seat(), bob: Seat(), carol: Seat());

    /// <summary>A creature whose one printed line is <paramref name="line"/>, bound as the binder binds a card's text.</summary>
    private static Creature Bearer(Player owner, string line)
    {
        var creature = new Creature(Fixture, "1R", 2, 2) { Owner = owner };
        var entity = new CardEntity { Name = Fixture, OracleText = line };
        foreach (var ability in OracleTriggeredAbilityBinder.Bind(creature, entity, controller: owner)) creature.AddAbility(ability);
        OptionalTriggerBinder.Bind(creature, line);
        return creature;
    }

    /// <summary>One shape of line: how it is set up and made to trigger, leaving exactly one firing waiting.</summary>
    private sealed record Shape(TextWhen When, string Line, Func<TestGame, Permanent, Task> Fire, bool Placed = true);

    private static readonly FrozenDictionary<string, Shape> Shapes = new Dictionary<string, Shape>
    {
        // CR 603.6a
        ["EntersSelf"] = new(TextWhen.EntersSelf, "When ~ enters, you gain 3 life.",
            (game, bearer) => { game.Enter(game.Alice, bearer); return Task.CompletedTask; }, Placed: false),
        // CR 603.6c, 603.10a, 700.4
        ["DiesSelf"] = new(TextWhen.DiesSelf, "When ~ dies, you gain 4 life.",
            (game, bearer) => { Kill(game, bearer); return Task.CompletedTask; }),
        // CR 508.3a
        ["AttacksSelf"] = new(TextWhen.AttacksSelf, "Whenever ~ attacks, you gain 2 life.",
            (game, bearer) => Evaluate(game, new CreatureAttacksEvent(bearer, game.Bob))),
        // CR 510.2
        ["DealsCombatDamageToAPlayerSelf"] = new(TextWhen.DealsCombatDamageToAPlayerSelf,
            "Whenever ~ deals combat damage to a player, you gain 5 life.",
            (game, bearer) => Evaluate(game, new CombatDamageDealtEvent(bearer, game.Bob, 3))),
        // CR 503.1a
        ["YourUpkeep"] = new(TextWhen.YourUpkeep, "At the beginning of your upkeep, you gain 6 life.",
            (game, _) => Evaluate(game, new StepStartedEvent(StepStateType.Upkeep, game.Alice))),
        // CR 513.1
        ["YourEndStep"] = new(TextWhen.YourEndStep, "At the beginning of your end step, you gain 7 life.",
            (game, _) => Evaluate(game, new StepStartedEvent(StepStateType.End, game.Alice))),
        // CR 603.6a, 603.2c
        ["LandEntersUnderYourControl"] = new(TextWhen.LandEntersUnderYourControl,
            "Landfall — Whenever a land you control enters, you gain 8 life.",
            (game, _) => { game.Enter(game.Alice, "Forest"); return Task.CompletedTask; }),
        // CR 603.6a, 603.2c
        ["AnotherCreatureYouControlEnters"] = new(TextWhen.AnotherCreatureYouControlEnters,
            "Whenever another creature you control enters, you gain 9 life.",
            (game, _) => { game.Enter(game.Alice, "Grizzly Bears"); return Task.CompletedTask; }),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static IEnumerable<object[]> Cases() =>
        from name in Shapes.Keys
        from stacked in new[] { false, true }
        from supplied in new[] { false, true }
        select new object[] { name, stacked, supplied };

    private static Task Evaluate(TestGame game, GameEvent e)
    {
        game.Services.Triggers.EvaluateTriggers(e);
        return Task.CompletedTask;
    }

    private static void Kill(TestGame game, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }

    /// <summary>The copy's own agents, by seat, so a case can answer what the copy asks.</summary>
    private sealed class Agents
    {
        public Dictionary<Guid, ScriptedAgent> BySeat { get; } = [];

        public ScriptedAgent Make(Player seat) => BySeat[seat.Id] = new ScriptedAgent { PlainAnswers = true };
    }

    private static SandboxGame Copy(Majik.Core.Game.Game game, bool supplied, Agents? agents = null) =>
        SandboxGame.From(game.Players, new GameRandom(1), (agents ?? new Agents()).Make,
            supplied ? game.Services.Stack : null, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private static void AssertIsolated(SandboxGame copy, TestGame live)
    {
        // As in ACopyOfAGameSharesNothingTests, finish the lazy library bindings before walking the graph.
        foreach (var player in copy.Game.Players)
            foreach (var card in player.Zones.Library.GetCards()) ((Card)card).MaterializeBehaviour();
        GameGraph.Of(copy.Game).SharedWith(GameGraph.Of(live.Game)).Should().BeEmpty();
    }

    /// <summary>What a seat has: life, cards in hand, and the power of each creature it controls.</summary>
    private static string Outcome(Majik.Core.Game.Game game)
    {
        using var scope = game.EnterScope();
        return string.Join(" | ", game.Players.Select(player =>
            $"{player.LifeTotal}/{player.Zones.Hand.GetCards().Count()}/{player.Zones.Library.GetCards().FirstOrDefault()?.Name}/"
            + string.Join(",", player.Zones.Battlefield.GetCards().OfType<Permanent>().OrderBy(c => c.Name, StringComparer.Ordinal)
                .ThenBy(c => c.InstanceId).Select(c => $"{c.Name}:{c.GetEffectivePower()}"))));
    }

    private static async Task DriveAsync(SandboxGame copy)
    {
        using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
    }

    private static async Task DriveAsync(TestGame live) => await live.ResolveAsync();

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EveryTextShape_IsCarriedWhileItWaitsAndWhileItIsStacked_AndResolvesInTheCopyOnly(
        string name, bool stacked, bool supplied)
    {
        using var live = Game();
        live.SetTurn(live.Alice);
        var shape = Shapes[name];
        var bearer = Bearer(live.Alice, shape.Line);
        if (shape.Placed) live.Place(live.Alice, bearer);
        await shape.Fire(live, bearer);
        live.Services.Triggers.PendingCount.Should().Be(1, "one firing waits for the stack (CR 603.3)");
        var firing = (TriggeredAbility)live.Services.Triggers.WaitingOrDelayed.Single();
        firing.Program.Should().BeOfType<TriggerProgram.TextProgram>().Which.When.Should().Be(shape.When);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var ids = live.Services.Stack.GetEntryIds();
        ids.Count.Should().Be(stacked ? 1 : 0);
        var before = Fingerprint(live.Game);
        var outcomeBefore = Outcome(live.Game);

        var fork = Copy(live.Game, supplied);
        var sibling = Copy(live.Game, supplied);
        var child = Copy(fork.Game, supplied);
        var siblingBefore = Fingerprint(sibling.Game);

        foreach (var copy in new[] { fork, sibling, child })
        {
            copy.State.StackCopyIssues.Should().BeEmpty(name);
            copy.State.OccurrenceIssues.Should().BeEmpty(name);
            copy.State.IsComplete.Should().BeTrue();
            copy.Game.Services.Stack.GetEntryIds().Should().Equal(ids, "an entry keeps its id (CR 113.7a)");
            copy.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);
            var carried = (TriggeredAbility)(stacked
                ? copy.Game.Services.Stack.Top!
                : copy.Game.Services.Triggers.WaitingOrDelayed.Single());
            // The firing is the one it was: the same identity, the same controller, none of the copy's own.
            (carried.Id, carried.Timestamp, carried.ReplayTriggerSlot).Should().Be((firing.Id, firing.Timestamp, firing.ReplayTriggerSlot));
            carried.ControllerWhenTriggered.Should().BeSameAs(copy.Game.Players[0]);
            ((Card)carried.Source).InstanceId.Should().Be(((Card)firing.Source).InstanceId);
            carried.Source.Should().NotBeSameAs(firing.Source, "the copy holds its own card");
            carried.Should().NotBeSameAs(firing);
            carried.Program.Should().Be(firing.Program, "the copy builds the same line");
            Outcome(copy.Game).Should().Be(outcomeBefore);
        }

        await DriveAsync(fork);
        var resolvedInTheCopy = Outcome(fork.Game);
        resolvedInTheCopy.Should().NotBe(outcomeBefore, "the copy resolved it");
        fork.Game.Services.Stack.Count.Should().Be(0);
        fork.Game.Services.Triggers.PendingCount.Should().Be(0);
        Fingerprint(live.Game).Should().Be(before, "what a copy does is its own");
        Fingerprint(sibling.Game).Should().Be(siblingBefore);
        Outcome(child.Game).Should().Be(outcomeBefore);

        await DriveAsync(child);
        Outcome(child.Game).Should().Be(resolvedInTheCopy);

        await DriveAsync(live);
        Outcome(live.Game).Should().Be(resolvedInTheCopy, "the copy resolved it as the game does");
        await DriveAsync(sibling);
        Outcome(sibling.Game).Should().Be(resolvedInTheCopy);
    }

    [Theory] // CR 101.4, 603.3b, 603.10a. The active seat is in the middle and the deaths are in reverse order.
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SimultaneousDeaths_KeepApnapOrderAndShareNoMutableState(bool stacked, bool supplied)
    {
        using var live = Game();
        live.SetTurn(live.Bob);
        var cards = live.Players.Select(p => Bearer(p, Shapes["DiesSelf"].Line)).ToArray();
        foreach (var card in cards) live.Place(card.Owner!, card);
        Kill(live, cards[0], cards[2], cards[1]);
        live.Services.Triggers.PendingCount.Should().Be(3);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Bob);
        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        AssertIsolated(fork, live);
        if (!stacked)
        {
            live.Services.Triggers.PutPendingTriggersOnStack(live.Bob);
            using var scope = fork.Driver.Open();
            fork.Game.Services.Triggers.PutPendingTriggersOnStack(fork.Game.Players[1]);
        }
        foreach (var game in new[] { live.Game, fork.Game })
            game.Services.Stack.GetAll().Cast<TriggeredAbility>().Select(t => t.Controller)
                .Should().Equal(game.Players[1], game.Players[2], game.Players[0]);
        if (stacked) fork.Game.Services.Stack.GetEntryIds().Should().Equal(live.Services.Stack.GetEntryIds());
        await DriveAsync(fork);
        fork.Game.Players.Select(p => p.LifeTotal).Should().Equal(24, 24, 24);
        live.Players.Select(p => p.LifeTotal).Should().Equal(20, 20, 20);
        await DriveAsync(live);
        Outcome(fork.Game).Should().Be(Outcome(live.Game));
    }

    [Theory] // CR 603.6c, 503.1a. Both shapes also occur on playable cards without named factories.
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlayableDeathAndUpkeep_CreateTokensOnlyInTheResolvingGame(bool upkeep)
    {
        using var live = new TestGame(alice: Seat(), bob: Seat(), playersGame: true);
        live.SetTurn(live.Alice);
        if (upkeep)
        {
            live.Place(live.Alice, "Growing Ranks");
            var bears = (Permanent)live.Place(live.Alice, "Grizzly Bears");
            using (live.Game.EnterScope()) TokenFactory.CreateCopies(bears, live.Alice, 1, live.Services.Zones);
            await Evaluate(live, new StepStartedEvent(StepStateType.Upkeep, live.Alice));
        }
        else Kill(live, (Permanent)live.Place(live.Alice, "Grim Initiate"));

        var firing = (TriggeredAbility)live.Services.Triggers.WaitingOrDelayed.Single();
        firing.Program.Should().BeOfType<TriggerProgram.TextProgram>().Which.When.Should()
            .Be(upkeep ? TextWhen.YourUpkeep : TextWhen.DiesSelf);
        static int Tokens(Player p) => p.Zones.Battlefield.GetCards().OfType<Permanent>().Count(c => c.IsToken);
        var before = Tokens(live.Alice);
        var agents = new Agents();
        var fork = Copy(live.Game, supplied: true, agents);
        fork.State.IsComplete.Should().BeTrue();
        if (upkeep)
        {
            agents.BySeat[live.Alice.Id].QueueFromBattlefield(tokens => tokens[0]);
            live.Script(live.Alice).QueueFromBattlefield(tokens => tokens[0]);
        }
        await DriveAsync(fork);
        Tokens(fork.Game.Players[0]).Should().Be(before + 1);
        Tokens(live.Alice).Should().Be(before);
        await DriveAsync(live);
        Outcome(fork.Game).Should().Be(Outcome(live.Game));
    }

    [Theory] // CR 603.3a: "you" is the controller as it triggered; a later change of control does not change who it was for.
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ATakenSource_DoesNotChangeWhoTheFiringWasFor(bool stacked, bool supplied)
    {
        using var live = Game();
        var bearer = Bearer(live.Alice, Shapes["EntersSelf"].Line);
        live.Enter(live.Alice, bearer);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        using (live.Game.EnterScope()) live.Services.Effects.Register(ControlEffects.Gain(bearer, live.Bob));
        bearer.Controller.Should().BeSameAs(live.Bob);
        var lives = live.Players.Select(p => p.LifeTotal).ToArray();

        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        await DriveAsync(fork);
        fork.Game.Players.Select(p => p.LifeTotal).Should().Equal(lives[0] + 3, lives[1], lives[2]);
        await DriveAsync(live);
        live.Players.Select(p => p.LifeTotal).Should().Equal(lives[0] + 3, lives[1], lives[2]);
    }

    [Theory] // CR 603.10a, 400.7: a dies trigger of a creature a seat took is the controller's it had as it died.
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ADiesTriggerOfAStolenCreature_IsTheThiefs(bool stacked, bool supplied)
    {
        using var live = Game();
        var bearer = Bearer(live.Alice, Shapes["DiesSelf"].Line);
        live.Place(live.Alice, bearer);
        using (live.Game.EnterScope()) live.Services.Effects.Register(ControlEffects.Gain(bearer, live.Bob));
        Kill(live, bearer);
        live.Services.Triggers.PendingCount.Should().Be(1);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Bob);
        var lives = live.Players.Select(p => p.LifeTotal).ToArray();

        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        await DriveAsync(fork);
        fork.Game.Players.Select(p => p.LifeTotal).Should().Equal(lives[0], lives[1] + 4, lives[2]);
        await DriveAsync(live);
        live.Players.Select(p => p.LifeTotal).Should().Equal(lives[0], lives[1] + 4, lives[2]);
    }

    [Theory] // CR 400.7, 113.7a, 608.2h: a copy made while the firing is on the stack keeps it when the source has since left.
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASourceThatLeft_StillGivesItsStackedFiringToItsController(bool supplied)
    {
        using var live = Game();
        var bearer = Bearer(live.Alice, Shapes["AttacksSelf"].Line);
        live.Place(live.Alice, bearer);
        await Evaluate(live, new CreatureAttacksEvent(bearer, live.Bob));
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        live.Leave(bearer, ZoneType.Hand);
        live.Services.Stack.Count.Should().Be(1);
        var lives = live.Players.Select(p => p.LifeTotal).ToArray();

        var fork = Copy(live.Game, supplied);
        fork.State.StackCopyIssues.Should().BeEmpty();
        await DriveAsync(fork);
        fork.Game.Players.Select(p => p.LifeTotal).Should().Equal(lives[0] + 2, lives[1], lives[2]);
        await DriveAsync(live);
        live.Players.Select(p => p.LifeTotal).Should().Equal(lives[0] + 2, lives[1], lives[2]);
    }

    [Theory] // CR 707.2: a token copy of the bearer has its own ability and its own firing; forking copies none (CR 707.10).
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATokenCopyOfTheBearer_HasItsOwnFiring(bool supplied)
    {
        using var live = Game();
        var land = (Permanent)live.Place(live.Alice, "Adventurer's Inn");
        live.Services.Triggers.EvaluateTriggers(new CardMovedEvent(land, ZoneType.Hand, ZoneType.Battlefield));
        using (live.Game.EnterScope()) TokenFactory.CreateCopies(land, live.Bob, 1, live.Services.Zones);
        var waiting = live.Services.Triggers.WaitingOrDelayed.Select(t => t.Id).ToArray();
        waiting.Should().HaveCountGreaterThan(1).And.OnlyHaveUniqueItems();
        live.Services.Triggers.WaitingOrDelayed.Should().OnlyContain(t => ((TriggeredAbility)t).Program is TriggerProgram.TextProgram);

        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        fork.Game.Services.Triggers.WaitingOrDelayed.Select(t => t.Id).Should().Equal(waiting);
        await DriveAsync(fork);
        await DriveAsync(live);
        Outcome(live.Game).Should().Be(Outcome(fork.Game));
    }

    [Fact] // A new shape of line gets a fork case here before it is carried by anything else.
    public void EveryShapeOfLine_HasAForkCaseHere() =>
        Shapes.Values.Select(shape => shape.When).Should().BeEquivalentTo(Enum.GetValues<TextWhen>());

    /// <summary>The seats put what waits on the stack as the game does, choosing the targets (CR 603.3d).</summary>
    private static async Task StackAsync(TestGame live)
    {
        using var scope = live.Game.EnterScope();
        await live.Services.Triggers.PutPendingTriggersOnStackAsync(live.Alice,
            live.Players.ToDictionary(player => player, player => (IPlayerAgent)live.Script(player)), live.Context());
    }

    private static Permanent Of(Majik.Core.Game.Game game, Card original) =>
        (Permanent)game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).Single(card => card.InstanceId == original.InstanceId);

    private static int PowerOf(Majik.Core.Game.Game game, Permanent original)
    {
        using var scope = game.EnterScope();
        return Of(game, original).GetEffectivePower();
    }

    private const string Peaks = "Teetering Peaks"; // "When this land enters, target creature gets +2/+0 until end of turn."
    private const string Mire = "Mortuary Mire"; // "When this land enters, you may put target creature card from your graveyard on top of your library."

    [Theory] // CR 603.3d, 115.1, 400.7: a target chosen as it went on the stack is kept, and not asked for again.
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStackedTarget_IsKeptAsTheObjectItWas_AndNotAskedAgain(bool supplied)
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([victim]);
        var peaks = live.Enter(live.Alice, Peaks);
        await StackAsync(live);
        // The grammar reads this line (#6296): its firing is a frame's, and its target is held the same way.
        ((TriggeredAbility)live.Services.Stack.Top!).Program.Should().BeOfType<TriggerProgram.FrameProgram>();
        var before = Fingerprint(live.Game);

        var agents = new Agents();
        var fork = Copy(live.Game, supplied, agents);
        var child = Copy(fork.Game, supplied);
        foreach (var copy in new[] { fork, child })
        {
            copy.State.IsComplete.Should().BeTrue();
            AssertIsolated(copy, live);
            var standing = Of(copy.Game, peaks).Abilities.OfType<TriggeredAbility>().Single();
            standing.HeldTargetsForChange.Slots.Should().BeEmpty("only the stacked firing keeps its choice");
            standing.HeldTargetsForChange.Should().NotBeSameAs(HeldTargets.None);
            var held = ((TriggeredAbility)copy.Game.Services.Stack.Top!).HeldTargetsForChange.Slots.Single().Single();
            held.Chosen.Should().BeSameAs(Of(copy.Game, victim), "the copy's own object, never the live one");
            held.Object.Should().Be(victim.Ref);
        }

        await DriveAsync(fork);
        PowerOf(fork.Game, victim).Should().Be(4);
        agents.BySeat.Values.Sum(agent => agent.TargetRequestsSeen.Count).Should().Be(0, "no second target prompt");
        PowerOf(child.Game, victim).Should().Be(2);
        Fingerprint(live.Game).Should().Be(before);
        await DriveAsync(live);
        PowerOf(live.Game, victim).Should().Be(4);
    }

    [Theory] // CR 603.3d: a firing still waiting has no target yet; the copy's seat chooses it as the firing goes on the stack.
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingTarget_IsChosenByTheCopy_NotTheGameItWasCopiedFrom(bool supplied)
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        live.Enter(live.Alice, Peaks);
        var agents = new Agents();
        var fork = Copy(live.Game, supplied, agents);
        fork.State.IsComplete.Should().BeTrue();
        agents.BySeat[fork.Game.Players[0].Id].QueueTargets([Of(fork.Game, victim)]);

        await DriveAsync(fork);
        PowerOf(fork.Game, victim).Should().Be(4);
        agents.BySeat[fork.Game.Players[0].Id].TargetRequestsSeen.Should().ContainSingle();
        live.Script(live.Alice).TargetRequestsSeen.Should().BeEmpty("the live seat was not asked");
        PowerOf(live.Game, victim).Should().Be(2);
    }

    [Theory] // CR 400.7, 608.2b: a target that has since changed object stays illegal in the copy, as in the game.
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABlinkedTarget_StaysIllegal(bool supplied)
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([victim]);
        live.Enter(live.Alice, Peaks);
        await StackAsync(live);
        live.Leave(victim, ZoneType.Hand);
        using (live.Game.EnterScope()) live.Services.Zones.MoveCard(victim, ZoneType.Hand, ZoneType.Battlefield, live.Bob);

        var fork = Copy(live.Game, supplied);
        fork.State.IsComplete.Should().BeTrue();
        await DriveAsync(fork);
        PowerOf(fork.Game, victim).Should().Be(2, "the object that was targeted is gone (CR 400.7)");
        await DriveAsync(live);
        PowerOf(live.Game, victim).Should().Be(2);
    }

    [Fact] // No ghost: a target of a seat the copy lacks ends the attempt, and is said.
    public async Task ATargetOfASeatTheCopyLacks_IsReported_AndNeverReadFromTheLiveGame()
    {
        using var live = Game();
        var victim = (Permanent)live.Place(live.Carol, "Grizzly Bears");
        live.Script(live.Alice).QueueTargets([victim]);
        live.Enter(live.Alice, Peaks);
        await StackAsync(live);

        var (copy, state) = GameBuilder.BuildCopy([live.Alice, live.Bob], live.Services.Stack);
        copy.Services.Stack.Count.Should().Be(0);
        var issue = state.StackCopyIssues.Should().ContainSingle().Which;
        (issue.Kind, issue.Reasons).Should().Be((StackCopyKind.Trigger, StackCopyReason.UnmappedOperand));
        state.IsComplete.Should().BeFalse();
    }

    [Theory] // CR 603.5, 603.3d: "you may" is asked as it resolves, by the copy's seat, once; "up to one" with none chosen keeps its slot.
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task AnOptionalLine_IsAskedInTheCopyAsItResolves_AndTheGamesSeatIsNotAsked(bool supplied, bool yes)
    {
        using var live = Game();
        var bears = (Permanent)live.Place(live.Alice, "Grizzly Bears", ZoneType.Graveyard);
        live.Script(live.Alice).QueueTargets([bears]);
        live.Enter(live.Alice, Mire);
        var firing = (TriggeredAbility)live.Services.Triggers.WaitingOrDelayed.Single();
        firing.OptionalPrompt.Should().NotBeNull("the line says \"you may\"");
        firing.Program.Should().BeOfType<TriggerProgram.TextProgram>().Which.Prompt.Should().Be(firing.OptionalPrompt);
        await StackAsync(live);
        var before = Fingerprint(live.Game);

        var agents = new Agents();
        var fork = Copy(live.Game, supplied, agents);
        fork.State.IsComplete.Should().BeTrue();
        var carried = (TriggeredAbility)fork.Game.Services.Stack.Top!;
        carried.OptionalPrompt.Should().Be(firing.OptionalPrompt);
        var agent = agents.BySeat[live.Alice.Id];
        agent.YesNoAsked.Should().BeEmpty("nothing is asked as the copy is made");
        agent.QueueYesNo(yes);

        await DriveAsync(fork);
        agent.YesNoAsked.Should().ContainSingle("the copy's seat answers the question as the ability resolves");
        fork.Game.Players[0].Zones.Library.GetCards().First().Name.Should().Be(yes ? "Grizzly Bears" : "Forest");
        live.Script(live.Alice).YesNoAsked.Should().BeEmpty("the game's seat was not asked");
        Fingerprint(live.Game).Should().Be(before);

        live.Script(live.Alice).QueueYesNo(!yes);
        await DriveAsync(live);
        live.Alice.Zones.Library.GetCards().First().Name.Should().Be(yes ? "Forest" : "Grizzly Bears", "the game decides for itself");
    }

    [Theory]
    [InlineData("prompt")]
    [InlineData("limit")]
    [InlineData("mode")]
    [InlineData("division")]
    [InlineData("if")]
    [InlineData("extra slot")]
    [InlineData("grant")]
    public void ALineWithUnsupportedChoices_CannotFallBackToAnOlderMarker(string change)
    {
        using var live = Game();
        var card = Bearer(live.Alice, Shapes["DiesSelf"].Line);
        live.Place(live.Alice, card);
        var ability = card.Abilities.OfType<TriggeredAbility>().Single();
        var program = ability.Program!;
        if (change is "limit" or "if")
            ability = new TriggeredAbility(card, live.Alice, ability.Condition, effects: ability.Effects,
                interveningIf: change == "if" ? () => true : null)
            {
                Program = program,
                OnceEachTurnLine = change == "limit" ? "Once per turn" : null,
            };
        if (change == "grant") ability.GrantedByConditionalSelfGrant = true;
        // The question is part of the line only when the line is what asked it.
        if (change is "prompt" or "grant")
        {
            ability.MakeOptional(new OptionalTriggerPrompt("Gain it?", BotIntent.None));
            ability.Program = program;
        }
        if (change == "mode") ability.SetChosenModes([1]);
        if (change == "division") ability.SetChosenDamageDivision([new(live.Bob, 0, 1)]);
        if (change == "extra slot") ability.SetChosenTargets([[live.Bob]]);

        live.Services.Triggers.EnqueuePending(ability);
        foreach (var supplied in new[] { false, true })
            Copy(live.Game, supplied).State.OccurrenceIssues.Should().ContainSingle().Which.Reasons
                .Should().Be(StackCopyReason.UnsupportedTrigger);
        live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        foreach (var supplied in new[] { false, true })
            Copy(live.Game, supplied).State.StackCopyIssues.Should().ContainSingle().Which.Reasons
                .Should().Be(StackCopyReason.UnsupportedTrigger);
    }

    [Fact] // The binder's own riders are not the line: they are reported, not rebuilt as something else.
    public void ALineWithARiderTheBinderBuildsByItself_IsNotAProgram()
    {
        using var live = Game();
        var plain = Bearer(live.Alice, "Whenever ~ deals combat damage to a player, you gain 1 life.");
        plain.Abilities.OfType<TriggeredAbility>().Single().Program.Should().BeOfType<TriggerProgram.TextProgram>();
        var rider = Bearer(live.Alice,
            "Whenever ~ deals combat damage to a player, you gain 1 life and that player exiles the top card of their library.");
        rider.Abilities.OfType<TriggeredAbility>().Single().Program.Should().BeNull();
        var draws = Bearer(live.Alice,
            "Whenever another creature you control enters, you gain 1 life. If this is the second time this ability has resolved this turn, draw a card instead.");
        draws.Abilities.OfType<TriggeredAbility>().Single().Program.Should().BeNull();
        var conditional = Bearer(live.Alice, "At the beginning of the end step, if you control no artifacts, sacrifice ~.");
        conditional.Abilities.OfType<TriggeredAbility>().Single().InterveningIf.Should().NotBeNull();
        foreach (var card in new[] { rider, draws, conditional })
        {
            live.Place(live.Alice, card);
            live.Services.Triggers.EnqueuePending(card.Abilities.OfType<TriggeredAbility>().Single());
        }
        foreach (var stacked in new[] { false, true })
        {
            if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
            foreach (var supplied in new[] { false, true })
            {
                var copy = Copy(live.Game, supplied);
                copy.State.IsComplete.Should().BeFalse();
                var reasons = stacked ? copy.State.StackCopyIssues.Select(i => i.Reasons)
                    : copy.State.OccurrenceIssues.Select(i => i.Reasons);
                reasons.Should().Equal(Enumerable.Repeat(StackCopyReason.UnsupportedTrigger, 3));
                if (supplied) Assert.Throws<IncompleteStackCopyException>(() => copy.Driver);
            }
        }
        // A card built for a game of its own is not restored by a program: a program holds no object of any game.
        var withPlayers = new Creature(Fixture, "1R", 2, 2) { Owner = live.Alice };
        OracleTriggeredAbilityBinder.Bind(withPlayers, new CardEntity { Name = Fixture, OracleText = "When ~ enters, you gain 1 life." },
            live.Alice, live.Players).Single().Program.Should().BeNull();
    }

    [Fact] // The program is shared, and it is data.
    public void ATextProgramIsTheLine_ThatEveryCopyShares()
    {
        using var game = Game();
        var ability = Bearer(game.Alice, Shapes["EntersSelf"].Line).Abilities.OfType<TriggeredAbility>().Single();
        ability.Program.Should().Be(TriggerProgram.OfText(TextWhen.EntersSelf, "you gain 3 life"));
        ability.NewFiring().Program.Should().BeSameAs(ability.Program);
        SimRebinder.IsLeaf(typeof(TriggerProgram.TextProgram)).Should().BeTrue("every copy of a game shares it");
        ability.Program!.CanBuild.Should().BeTrue();
    }

    [Fact] // A copy shares nothing with its game: the ability that stands ready holds its own (empty) targets, not HeldTargets.None.
    public void AStandingAbilityOfACopy_HoldsItsOwnTargets_NotTheOneEveryGameShares()
    {
        using var live = Game();
        live.SetTurn(live.Alice);
        var bearer = Bearer(live.Alice, Shapes["EntersSelf"].Line);
        live.Place(live.Alice, bearer);
        var standing = bearer.Abilities.OfType<TriggeredAbility>().Single();
        standing.HeldTargetsForChange.Should().BeSameAs(HeldTargets.None, "the live game's own is the shared empty one");

        var fork = Copy(live.Game, supplied: false);
        var mine = fork.State.Players.SelectMany(p => p.Zones.GetZone(ZoneType.Battlefield).GetCards())
            .OfType<Permanent>().Single(c => c.Name == Fixture).Abilities.OfType<TriggeredAbility>().Single();
        mine.Should().NotBeSameAs(standing);
        mine.HeldTargetsForChange.Should().NotBeSameAs(HeldTargets.None, "a copy holds nothing of the live game's");
        mine.HeldTargetsForChange.Slots.Should().BeEmpty();
    }
}
