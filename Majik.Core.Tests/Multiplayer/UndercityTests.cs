using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.Multiplayer.DungeonTestKit;
using RulesGame = Majik.Core.Game.Game;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// Undercity (CR 309) and the initiative's two venture abilities (CR 725.2) in real games of three
/// seats. Every seat owns Undercity from the game's setup.
/// </summary>
public sealed class UndercityTests
{
    private static readonly string[] Deck =
        ["Forest", "Mountain", "Island", "Plains", "Swamp", "Forest", "Mountain", "Island", "Plains", "Swamp"];

    // ── The initiative ventures (CR 725.2, 725.4, 725.5) ────────────────

    [Fact]
    public async Task TheInitiativeVenturesOnEveryTakeAndInTheHoldersUpkeep()
    {
        using var table = Table();
        var (alice, bob, carol) = (table.Alice, table.Bob, table.Carol);
        var moved = table.Record<VentureMarkerMovedEvent>();
        var takes = table.Record<InitiativeTakenEvent>();
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();

        // Alice takes it: she enters Undercity, with no question of which dungeon.
        await TakeAsync(table, alice);
        Assert.Equal([(alice, "Secret Entrance")], Moves(moved));

        // Two of Bob's creatures hit her together: one takeover, then one venture for Bob.
        var first = Creature(table, bob, "First");
        var second = Creature(table, bob, "Second");
        table.Script(bob).QueueAttackers(new CombatPlan([new(first, alice), new(second, alice)]));
        moved.Clear();
        firings.Clear();
        await table.RunTurnAsync(bob);

        Assert.Same(bob, table.Game.Initiative);
        Assert.Equal([InitiativeTriggers.TakeoverKind, InitiativeTriggers.TakenKind],
            firings.Select(f => InitiativeTriggers.KindOf(f.Ability)).Where(k => k is not null));
        Assert.Equal([(bob, "Secret Entrance")], Moves(moved));

        // CR 725.5 — Bob takes it again: he ventures again, and picks the way down.
        moved.Clear();
        var asked = VentureQuestions(table);
        table.Script(bob).QueueMode(0);
        table.Script(bob).QueueTargets([first]);
        await TakeAsync(table, bob);
        Assert.Equal([(bob, "Forge")], Moves(moved));
        Assert.StartsWith("Forge", Assert.Single(asked)[0]);
        Assert.StartsWith("Lost Well", asked[0][1]);
        Assert.Equal(2, first.Counters.Count(CounterType.PlusOnePlusOne));

        // Bob's upkeep: one venture, his own.
        moved.Clear();
        table.Script(bob).QueueMode(0);
        table.Script(bob).QueueTargets([carol]);
        await table.RunTurnAsync(bob, turn: 3);
        Assert.Equal([(bob, "Trap!")], Moves(moved));
        Assert.Equal(15, carol.LifeTotal);

        // Alice's upkeep is not the holder's: nothing ventures.
        moved.Clear();
        await table.RunTurnAsync(alice, turn: 4);
        Assert.Empty(moved);

        // Bob concedes during Carol's turn: Carol takes it and ventures (CR 725.4).
        table.SetTurn(carol, turn: 5);
        takes.Clear();
        table.Game.Leave(bob, LeaveReason.Conceded);
        await table.ResolveAsync();

        Assert.Same(carol, table.Game.Initiative);
        var take = Assert.Single(takes);
        Assert.Equal((bob, carol), (take.Previous, take.Taker));
        Assert.Equal([(carol, "Secret Entrance")], Moves(moved));
        Assert.Null(bob.Venture.Current);
        Assert.Empty(bob.Venture.Completed);
    }

    /// <summary>CR 701.49d: a player in another dungeon advances in it.</summary>
    [Fact]
    public async Task TakingItInsideAnotherDungeonMovesInThatDungeon()
    {
        using var table = Table();
        table.Alice.Venture.SetOutsideTheGame([HallsDungeon(), .. DungeonCatalog.All]);
        table.Script(table.Alice).QueueMode(0); // the Halls, offered first
        await VentureAsync(table, table.Alice);
        var halls = Assert.IsType<Dungeon>(table.Alice.Venture.Current);

        await TakeAsync(table, table.Alice);

        Assert.Same(halls, table.Alice.Venture.Current);
        Assert.Equal((Halls, 1), (halls.Definition.Name, halls.Room));
    }

    /// <summary>CR 701.49: a "you venture" ability moves its controller, whoever's upkeep set it off.</summary>
    [Fact]
    public async Task AVentureAbilityOfItsControllerMovesTheControllerNotTheEventsPlayer()
    {
        using var table = Table();
        var source = Creature(table, table.Bob, "Guide");
        var trigger = new TriggeredAbility(source, table.Bob,
            new EventTriggerCondition<StepStartedEvent>((e, _) =>
                e.StepType == StepStateType.Upkeep && ReferenceEquals(e.Player, table.Alice)),
            effects: [Majik.Core.Abilities.VentureEffect.ForController(VentureQuality.Undercity)]);
        source.AddAbility(trigger);
        table.Services.Triggers.RegisterTriggeredAbility(trigger);

        await table.RunTurnAsync(table.Alice);

        Assert.Equal("Secret Entrance", Room(table.Bob));
        Assert.Null(table.Alice.Venture.Current);
    }

    /// <summary>Regression guard: "venture into the dungeon" never offers or enters Undercity.</summary>
    [Fact]
    public async Task VentureIntoTheDungeonNeverEntersUndercity()
    {
        using var table = Table();
        var asked = VentureQuestions(table);
        table.Script(table.Alice).QueueMode(2); // the last dungeon offered

        await VentureAsync(table, table.Alice);

        Assert.DoesNotContain(DungeonCatalog.Undercity.Name, Assert.Single(asked));
        Assert.False(table.Alice.Venture.Current!.Definition.IsUndercity);
    }

    [Fact]
    public async Task VentureIntoUndercityEntersItWithNoQuestion()
    {
        using var table = Table();
        var asked = VentureQuestions(table);

        await VentureAsync(table, table.Alice, VentureQuality.Undercity);

        Assert.Empty(asked);
        Assert.Equal(("Undercity", 0),
            (table.Alice.Venture.Current?.Definition.Name, table.Alice.Venture.Current?.Room));
    }

    // ── Each room (CR 309.4c) ───────────────────────────────────────────

    [Fact]
    public async Task SecretEntranceSearchesForABasicLandOnly()
    {
        using var table = Table();
        var dryad = table.Place(table.Alice, "Dryad Arbor", ZoneType.Library);
        var shell = table.Place(table.Alice, "Temple Garden", ZoneType.Library);
        var island = table.Alice.Zones.Library.GetCards().First(c => c.Name == "Island");
        var revealed = table.Record<CardRevealedEvent>();
        var shuffles = table.Record<LibraryShuffledEvent>();
        IReadOnlyList<ICard>? offered = null;
        table.Script(table.Alice).QueueLibraryPick(candidates =>
        {
            offered = candidates;
            return island;
        });

        await TakeAsync(table, table.Alice);

        Assert.NotNull(offered);
        Assert.Equal(Deck.Length, offered.Count);
        Assert.DoesNotContain(dryad, offered);
        Assert.DoesNotContain(shell, offered);
        Assert.Equal(ZoneType.Hand, island.Zone);
        Assert.Same(island, Assert.Single(revealed).Card);
        Assert.Single(shuffles, s => s.Player == table.Alice);
    }

    [Fact]
    public async Task ForgeTrapAndArchivesLeadToTheThrone()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        var mine = Creature(table, alice, "Mine");
        var completed = table.Record<DungeonCompletedEvent>();
        await TakeAsync(table, alice);

        // Forge: two +1/+1 counters on target creature.
        table.Script(alice).QueueMode(0);
        table.Script(alice).QueueTargets([mine]);
        await TakeAsync(table, alice);
        Assert.Equal(2, mine.Counters.Count(CounterType.PlusOnePlusOne));

        // Trap!: target player loses 5 life.
        table.Script(alice).QueueMode(0);
        table.Script(alice).QueueTargets([bob]);
        await TakeAsync(table, alice);
        Assert.Equal(15, bob.LifeTotal);

        // Archives: draw a card. It has one way down.
        var asked = VentureQuestions(table);
        var hand = alice.Zones.Hand.Count;
        await TakeAsync(table, alice);
        Assert.Empty(asked);
        Assert.Equal(hand + 1, alice.Zones.Hand.Count);
        Assert.Equal("Archives", Room(alice));

        // Throne of the Dead Three: a creature card of the top ten enters with three counters and hexproof.
        var deep = Stack(table, alice, ["Grizzly Bears", "Hill Giant", "Forest", "Mountain", "Island",
            "Plains", "Swamp", "Forest", "Mountain", "Island", "Elvish Mystic"]);
        var (bears, giant, mystic) = (deep[0], deep[1], deep[10]);
        var revealed = table.Record<CardRevealedEvent>();
        var shuffles = table.Record<LibraryShuffledEvent>();
        IReadOnlyList<ICard>? offered = null;
        table.Script(alice).QueueFromRevealed((_, eligible) =>
        {
            offered = eligible;
            return giant;
        });
        await TakeAsync(table, alice);

        Assert.Equal([bears, giant], offered);
        Assert.Equal(10, revealed.Count);
        var creature = Assert.IsAssignableFrom<Permanent>(giant);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Same(alice, creature.Controller);
        Assert.Equal(3, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(creature.HasEffectiveKeyword("Hexproof"));
        Assert.Equal(ZoneType.Library, bears.Zone);
        Assert.Equal(ZoneType.Library, mystic.Zone);
        Assert.Single(shuffles);
        // CR 704.5t — the bottommost room's ability has left the stack.
        Assert.Single(completed);
        Assert.Null(alice.Venture.Current);
        Assert.Equal(["Undercity"], alice.Venture.Completed);

        // Hexproof lasts until Alice's next turn.
        await table.RunTurnAsync(bob);
        Assert.True(creature.HasEffectiveKeyword("Hexproof"));
        await table.RunTurnAsync(alice, turn: 3);
        Assert.False(creature.HasEffectiveKeyword("Hexproof"));
        // In her upkeep she entered Undercity anew.
        Assert.Equal("Secret Entrance", Room(alice));
    }

    [Fact]
    public async Task LostWellStashAndCatacombs()
    {
        using var table = Table();
        var alice = table.Alice;
        await TakeAsync(table, alice);

        // Lost Well: scry 2.
        var cards = Stack(table, alice, ["Grizzly Bears", "Hill Giant"]);
        table.Script(alice).QueueMode(1);
        table.Script(alice).QueueScryDecision(new ScryAction.ScryDecision([cards[0]], [cards[1]]));
        await TakeAsync(table, alice);
        Assert.Equal("Lost Well", Room(alice));
        Assert.Same(cards[1], alice.Zones.Library.GetCards().First());
        Assert.Same(cards[0], alice.Zones.Library.GetCards().Last());

        // Stash: a Treasure.
        var asked = VentureQuestions(table);
        table.Script(alice).QueueMode(1);
        await TakeAsync(table, alice);
        Assert.StartsWith("Arena", Assert.Single(asked)[0]);
        Assert.StartsWith("Stash", asked[0][1]);
        var treasure = Assert.Single(alice.Zones.Battlefield.GetCards());
        Assert.Equal("Treasure Token", treasure.Name);

        // Catacombs: a 4/1 black Skeleton with menace.
        await TakeAsync(table, alice);
        var skeleton = Assert.Single(alice.Zones.Battlefield.GetCards().OfType<Creature>());
        Assert.Equal("Skeleton Token", skeleton.Name);
        Assert.Equal((4, 1), (skeleton.Power, skeleton.Toughness));
        Assert.True(skeleton.HasEffectiveKeyword("Menace"));
        Assert.Equal([ManaColor.Black], CardColors.GetColors(skeleton));
        Assert.True(skeleton.IsToken);
        Assert.Equal("Catacombs", Room(alice));
        Assert.Single(asked);
    }

    [Theory]
    [InlineData(0, "Forge", 1, "Archives", 0)]
    [InlineData(1, "Lost Well", 0, "Catacombs", 1)]
    public async Task ArenaGoadsUntilYourNextTurn(int fromEntrance, string through, int toArena,
        string after, int fromArena)
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        var theirs = Creature(table, bob, "Theirs");
        await TakeAsync(table, alice);
        table.Script(alice).QueueMode(fromEntrance);
        if (through == "Forge") table.Script(alice).QueueTargets([theirs]);
        else table.Script(alice).QueueScryDecision(new ScryAction.ScryDecision([], alice.Zones.Library.GetCards().Take(2).ToList()));
        await TakeAsync(table, alice);
        Assert.Equal(through, Room(alice));

        table.Script(alice).QueueMode(toArena);
        table.Script(alice).QueueTargets([theirs]);
        await TakeAsync(table, alice);

        Assert.Equal("Arena", Room(alice));
        // Alice, the first seat, goads it (CR 701.15a).
        Assert.Equal(1u, RulesGame.GoadersOf(theirs));

        table.Script(alice).QueueMode(fromArena);
        await TakeAsync(table, alice);
        Assert.Equal(after, Room(alice));

        // Bob's own turn comes first; the goad ends as Alice's begins.
        table.Script(bob).QueueAttackers(new CombatPlan([new(theirs, table.Carol)]));
        await table.RunTurnAsync(bob);
        Assert.Equal(1u, RulesGame.GoadersOf(theirs));
        await table.RunTurnAsync(alice, turn: 3);
        Assert.Equal(0u, RulesGame.GoadersOf(theirs));
    }

    [Fact]
    public async Task TheThroneWithNoCreatureInTheTopTenStillShuffles()
    {
        using var table = Table();
        var alice = table.Alice;
        await ToArchivesAsync(table, alice);
        var shuffles = table.Record<LibraryShuffledEvent>();
        var revealed = table.Record<CardRevealedEvent>();
        var library = alice.Zones.Library.Count;

        await TakeAsync(table, alice);

        Assert.Equal(Math.Min(10, library), revealed.Count);
        Assert.Single(shuffles);
        Assert.Equal(library, alice.Zones.Library.Count);
        Assert.Empty(alice.Zones.Battlefield.GetCards().OfType<Creature>());
        Assert.Equal(["Undercity"], alice.Venture.Completed);
    }

    // ── Completion (CR 704.5t, 701.49c) ─────────────────────────────────

    [Fact]
    public async Task TakingItWhileTheThroneAbilityIsPendingCompletesUndercityAndEntersItAgain()
    {
        using var table = Table();
        var alice = table.Alice;
        await ToArchivesAsync(table, alice);
        var bears = Stack(table, alice, ["Grizzly Bears"])[0];
        var completed = table.Record<DungeonCompletedEvent>();
        var moved = table.Record<VentureMarkerMovedEvent>();
        Dungeon? first = null;
        AtPriority(table, alice, context => TopIs(context, "Throne of the Dead Three"), () =>
        {
            first = alice.Venture.Current;
            PushTake(table, alice);
        });

        await TakeAsync(table, alice);

        Assert.NotNull(first);
        Assert.Same(first, Assert.Single(completed).Dungeon);
        Assert.Equal(["Undercity"], alice.Venture.Completed);
        Assert.NotSame(first, alice.Venture.Current);
        Assert.Equal("Secret Entrance", Room(alice));
        Assert.Equal(["Throne of the Dead Three", "Secret Entrance"], moved.Select(m => m.Dungeon.Definition.Rooms[m.Room].Name));
        // CR 113.7a — the old Throne ability still resolved.
        Assert.Equal(ZoneType.Battlefield, bears.Zone);
    }

    // ── Trigger order (CR 603.3b) ───────────────────────────────────────

    [Fact]
    public async Task TheUpkeepVentureIsOrderedWithTheHoldersOtherTriggersInApnapOrder()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        await TakeAsync(table, alice);
        var mine = UpkeepLife(table, alice, alice);
        UpkeepLife(table, bob, alice);
        var ordered = new List<(Player, int)>();
        table.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is ChooseOrder<ITriggeredAbility> order) ordered.Add((order.For, order.Items.Count));
        };
        var stack = new List<(Player?, string?)>();
        table.Script(alice).QueuePriorityAt(StepStateType.Upkeep, context =>
        {
            stack = [.. context.Stack.GetAll().Select(o => ((Player?)o.Controller,
                InitiativeTriggers.KindOf((ITriggeredAbility)o)))];
            return PriorityAction.Pass;
        });
        table.Script(alice).QueueMode(0);
        table.Script(alice).QueueTargets([mine]);

        await table.RunTurnAsync(alice, turn: 3);

        Assert.Equal([(alice, 2)], ordered);
        // Bottom first: the active player's two, then Bob's.
        Assert.Equal(3, stack.Count);
        Assert.Equal([alice, alice, bob], stack.Select(o => o.Item1));
        Assert.Single(stack, o => o.Item2 == InitiativeTriggers.UpkeepKind);
    }

    // ── The holder leaves (CR 800.4a, 725.4) ────────────────────────────

    [Fact]
    public async Task AHolderLeavingWithTheirUpkeepVentureWaitingPassesItAndTheirDungeonLeaves()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        await TakeAsync(table, alice);
        var moved = table.Record<VentureMarkerMovedEvent>();
        var completed = table.Record<DungeonCompletedEvent>();
        table.Script(alice).QueuePriorityAt(StepStateType.Upkeep, context =>
        {
            _ = table.Game.ConcedeWhenNextChecked(alice);
            return PriorityAction.Pass;
        });

        await table.RunTurnAsync(alice, turn: 3);

        Assert.True(alice.HasLost);
        Assert.Same(bob, table.Game.Initiative);
        Assert.Equal([(bob, "Secret Entrance")], Moves(moved));
        Assert.Null(alice.Venture.Current);
        Assert.Empty(completed);
        Assert.Empty(table.Services.Stack.GetAll());
    }

    // ── Copies of a game ────────────────────────────────────────────────

    [Fact]
    public async Task ACopyVenturesForItsOwnPlayersIntoItsOwnUndercity()
    {
        using var table = Table();
        using (table.Game.EnterScope()) Assert.True(table.Game.TakeInitiative(table.Alice));

        var fork = Fork(table);
        var alice = fork.State.PlayerFor(table.Alice);
        await ResolveAsync(fork, alice);

        Assert.Equal("Secret Entrance", Room(alice));
        Assert.Same(alice, alice.Venture.Current!.Owner);
        Assert.Null(table.Alice.Venture.Current);
        Assert.Equal(1, table.Services.Triggers.PendingCount);

        await table.ResolveAsync();
        Assert.Equal("Secret Entrance", Room(table.Alice));
    }

    [Theory]
    [InlineData("Forge")]
    [InlineData("Throne of the Dead Three")]
    public async Task ACopyResolvesAStackedRoomAbilityOnItsOwnObjects(string room)
    {
        using var table = Table();
        var alice = table.Alice;
        var mine = Creature(table, alice, "Mine");
        if (room == "Forge") await TakeAsync(table, alice);
        else await ToArchivesAsync(table, alice);
        var bears = Stack(table, alice, ["Grizzly Bears"])[0];
        SandboxGame? fork = null;
        AtPriority(table, alice, context => TopIs(context, room), () => fork = Fork(table, table.Services.Stack));
        if (room == "Forge")
        {
            table.Script(alice).QueueMode(0);
            table.Script(alice).QueueTargets([mine]);
        }

        await TakeAsync(table, alice);

        Assert.NotNull(fork);
        var copy = fork.State.PlayerFor(alice);
        var copied = copy.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.InstanceId == mine.InstanceId);
        await ResolveAsync(fork, copy);
        if (room == "Forge")
        {
            Assert.NotSame(mine, copied);
            Assert.Equal(2, copied.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(2, mine.Counters.Count(CounterType.PlusOnePlusOne));
        }
        else
        {
            var entered = copy.Zones.Battlefield.GetCards().OfType<Creature>().Single(c => c.InstanceId == bears.InstanceId);
            Assert.NotSame(bears, entered);
            Assert.Equal(3, entered.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.True(entered.HasEffectiveKeyword("Hexproof"));
            Assert.Equal(["Undercity"], copy.Venture.Completed);
        }
    }

    // ── Scale ───────────────────────────────────────────────────────────

    /// <summary>Regression guard: listeners are bounded however often the initiative changes hands and players
    /// venture: three inherent abilities and one set of room abilities per seat.</summary>
    [Fact]
    public async Task FiveSeatsVenturingAndPassingTheInitiativeKeepRegistrationsBounded()
    {
        using var table = new TestGame(carol: new(), dave: new(), erin: new());
        foreach (var seat in table.Players)
        {
            seat.Venture.SetOutsideTheGame([.. DungeonCatalog.All, HallsDungeon()]);
            // At most one question per venture: the way down.
            for (var i = 0; i < 700; i++) table.Script(seat).QueueMode(0);
        }
        var triggers = table.Services.Triggers;
        var before = triggers.RegisteredCount;
        var most = before;
        using var scope = table.Game.EnterScope();

        for (var i = 0; i < 200; i++)
            foreach (var seat in table.Players)
            {
                await table.Game.VentureAsync(seat,
                    i % 2 == 0 ? VentureQuality.Undercity : VentureQuality.AnyDungeon, default);
                most = Math.Max(most, triggers.RegisteredCount);
            }
        for (var i = 0; i < 500; i++)
        {
            Assert.True(table.Game.TakeInitiative(table.Players[i % table.Players.Count]));
            most = Math.Max(most, triggers.RegisteredCount);
        }

        Assert.InRange(most, before + 3, before + 3 + table.Players.Count * DungeonCatalog.Undercity.Rooms.Count);
        Assert.All(table.Players, seat => Assert.NotEmpty(seat.Venture.Completed));
    }

    // ── The printed card ────────────────────────────────────────────────

    /// <summary>Regression guard: the card's rooms and arrows.</summary>
    [Fact]
    public void UndercityHasNineRoomsAndTheirArrows()
    {
        var undercity = DungeonCatalog.Undercity;

        Assert.True(undercity.IsUndercity);
        Assert.Equal(
            [
                "Secret Entrance > Forge, Lost Well",
                "Forge > Trap!, Arena",
                "Lost Well > Arena, Stash",
                "Trap! > Archives",
                "Arena > Archives, Catacombs",
                "Stash > Catacombs",
                "Archives > Throne of the Dead Three",
                "Catacombs > Throne of the Dead Three",
                "Throne of the Dead Three > ",
            ],
            undercity.Rooms.Select(r => $"{r.Name} > {string.Join(", ", r.LeadsTo.Select(i => undercity.Rooms[i].Name))}"));
        Assert.Equal(["Forge", "Trap!", "Arena"], undercity.Rooms.Where(r => r.Targets.Count > 0).Select(r => r.Name));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static TestGame Table()
    {
        var table = new TestGame(alice: new(Deck: Deck), bob: new(Deck: Deck), carol: new(Deck: Deck));
        table.SetTurn(table.Alice);
        return table;
    }

    private static void PushTake(TestGame table, Player player) =>
        table.PushSpell(player, new Instant("Take the initiative", "0"), new Effect("Take the initiative", context =>
        {
            context.Controller.Game!.TakeInitiative(context.Controller);
            return ValueTask.CompletedTask;
        }));

    private static async Task TakeAsync(TestGame table, Player player)
    {
        PushTake(table, player);
        await table.ResolveAsync();
    }

    // Secret Entrance, Forge (on a creature of their own), Trap! (on Bob), Archives.
    private static async Task ToArchivesAsync(TestGame table, Player player)
    {
        var target = Creature(table, table.Carol, "Forge target");
        await TakeAsync(table, player);
        table.Script(player).QueueMode(0);
        table.Script(player).QueueTargets([target]);
        await TakeAsync(table, player);
        table.Script(player).QueueMode(0);
        table.Script(player).QueueTargets([table.Bob]);
        await TakeAsync(table, player);
        await TakeAsync(table, player);
        Assert.Equal("Archives", Room(player));
    }

    private static Creature Creature(TestGame table, Player player, string name) =>
        table.Place(player, new Creature(name, "1", 2, 2));

    /// <summary>Put these cards on top of the player's library, the first on top.</summary>
    private static Card[] Stack(TestGame table, Player player, string[] names)
    {
        var cards = names.Select(name => table.Place(player, name, ZoneType.Library)).ToArray();
        var library = player.Zones.Library;
        foreach (var card in cards.Reverse())
        {
            library.RemoveCard(card);
            library.InsertCardAt(0, card);
        }
        return cards;
    }

    private static Creature UpkeepLife(TestGame table, Player controller, Player upkeepOf)
    {
        var source = Creature(table, controller, $"{controller.Name}'s upkeep");
        var trigger = new TriggeredAbility(source, controller,
            new EventTriggerCondition<StepStartedEvent>((e, _) =>
                e.StepType == StepStateType.Upkeep && ReferenceEquals(e.Player, upkeepOf)),
            effects: [new Effect("Gain 1 life", context =>
            {
                Fx.GainLife(context.Controller, 1);
                return ValueTask.CompletedTask;
            })]);
        source.AddAbility(trigger);
        table.Services.Triggers.RegisterTriggeredAbility(trigger);
        return source;
    }

    private static string? Room(Player player) =>
        player.Venture.Current is { } dungeon ? dungeon.Definition.Rooms[dungeon.Room].Name : null;

    private static (Player, string)[] Moves(IEnumerable<VentureMarkerMovedEvent> moved) =>
        [.. moved.Select(e => (e.Player, e.Dungeon.Definition.Rooms[e.Room].Name))];

    private static SandboxGame Fork(TestGame table, Majik.Core.Stack.Stack? stack = null) =>
        SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: stack);

    private static async Task ResolveAsync(SandboxGame fork, Player active)
    {
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(active, 1, StepStateType.PreCombatMain);
            await fork.Driver.PriorityRoundAsync();
        }
    }
}
