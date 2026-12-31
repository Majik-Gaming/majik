using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.Multiplayer.DungeonTestKit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Dungeons and venturing (CR 309, 701.49, 704.5t) in games of three seats.</summary>
public sealed class DungeonTests
{
    // ── Entering (CR 701.49a) ───────────────────────────────────────────

    [Fact]
    public async Task FirstVentureWithTwoDungeonsAsksWhichAndTriggersItsTopRoom()
    {
        using var table = ThreeSeats(HallsDungeon(), CryptDungeon());
        var asked = VentureQuestions(table);
        var moved = table.Record<VentureMarkerMovedEvent>();
        table.Script(table.Alice).QueueMode(1);
        TriggeredAbility? door = null;
        AtPriority(table, table.Alice, context => TopIs(context, "Door"),
            () => door = (TriggeredAbility)table.Services.Stack.GetAll()[^1]);

        await VentureAsync(table, table.Alice);

        Assert.Equal([Halls, Crypt], Assert.Single(asked));
        var dungeon = Assert.IsType<Dungeon>(table.Alice.Venture.Current);
        Assert.Equal(Crypt, dungeon.Definition.Name);
        Assert.Same(table.Alice, dungeon.Owner);
        Assert.Equal(0, dungeon.Room);
        Assert.NotNull(door);
        Assert.Same(dungeon, door.Source);
        Assert.Same(table.Alice, door.Controller);
        var marker = Assert.Single(moved);
        Assert.Same(table.Alice, marker.Player);
        Assert.Same(dungeon, marker.Dungeon);
        Assert.Equal(27, table.Alice.LifeTotal);
    }

    [Fact]
    public async Task CompletingTheLastRoomWithoutAnEligibleNewDungeonDoesNotCountAThirdMove()
    {
        using var table = ThreeSeats(DeepDungeon());
        var moved = table.Record<VentureMarkerMovedEvent>();
        var completed = table.Record<DungeonCompletedEvent>();
        PushVenture(table, table.Alice, VentureQuality.Undercity, times: 2);
        await table.Game.Services.Resolver.ResolveTopAsync(table.Services.Stack, table.Script, table.Context(table.Alice));
        await table.Game.VentureAsync(table.Alice, VentureQuality.AnyDungeon, default);
        await table.ResolveAsync();

        Assert.Equal(2, table.Alice.Venture.VenturesThisTurn);
        Assert.Equal(2, moved.Count);
        Assert.Single(completed);
        Assert.Null(table.Alice.Venture.Current);
        Assert.Equal(50, table.Alice.LifeTotal);
    }

    // ── Moving (CR 701.49b) ─────────────────────────────────────────────

    [Theory]
    [InlineData(0, 3, 0)]
    [InlineData(1, 0, 1)]
    public async Task OneExitIsFollowedAndTwoExitsAreAsked(int exit, int roomGain, int counters)
    {
        using var table = ThreeSeats(HallsDungeon());
        var bears = (Permanent)table.Place(table.Alice, "Grizzly Bears");
        var asked = VentureQuestions(table);

        await VentureAsync(table, table.Alice);
        await VentureAsync(table, table.Alice);

        Assert.Empty(asked);
        Assert.Equal(1, table.Alice.Venture.Current?.Room);
        Assert.Equal(23, table.Alice.LifeTotal);

        table.Script(table.Alice).QueueMode(exit);
        if (counters > 0) table.Script(table.Alice).QueueTargets([bears]);
        await VentureAsync(table, table.Alice);

        var options = Assert.Single(asked);
        Assert.Equal(2, options.Length);
        Assert.StartsWith("Left", options[0]);
        Assert.StartsWith("Right", options[1]);
        Assert.Equal(2 + exit, table.Alice.Venture.Current?.Room);
        Assert.Equal(23 + roomGain, table.Alice.LifeTotal);
        Assert.Equal(counters, bears.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // ── Room abilities are targeted triggers (CR 309.4c, 603.3d) ────────

    [Fact]
    public async Task ARoomThatTargetsCannotTargetAnOpponentsHexproofCreature()
    {
        using var table = ThreeSeats(HallsDungeon());
        var bogle = (Permanent)table.Place(table.Bob, "Slippery Bogle");
        var bears = (Permanent)table.Place(table.Bob, "Grizzly Bears");
        await ToTheGalleryAsync(table, table.Alice);
        table.Script(table.Alice).QueueMode(1);
        table.Script(table.Alice).QueueTargets([bears]);

        await VentureAsync(table, table.Alice);

        var request = Assert.Single(table.Script(table.Alice).TargetRequestsSeen);
        Assert.Contains(bears, request.LegalCandidates);
        Assert.DoesNotContain(bogle, request.LegalCandidates);
        Assert.Equal(1, bears.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, bogle.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ARoomAbilityWithNoLegalTargetIsRemovedAndTheMarkerStays()
    {
        using var table = ThreeSeats(HallsDungeon());
        var bogle = (Permanent)table.Place(table.Bob, "Slippery Bogle");
        await VentureAsync(table, table.Alice);
        await VentureAsync(table, table.Alice);
        table.Script(table.Alice).QueueMode(1);

        await VentureAsync(table, table.Alice);

        Assert.Empty(table.Services.Stack.GetAll());
        Assert.Equal(0, table.Services.Triggers.PendingCount);
        Assert.Equal(3, table.Alice.Venture.Current?.Room);
        Assert.Equal(0, bogle.Counters.Count(CounterType.PlusOnePlusOne));

        await VentureAsync(table, table.Alice);

        Assert.Equal([Halls], table.Alice.Venture.Completed);
        Assert.Equal(28, table.Alice.LifeTotal);
    }

    [Fact]
    public async Task ABottomRoomAbilityWithNoLegalTargetLeavesTheDungeonCompletedAtOnce()
    {
        using var table = ThreeSeats(CryptDungeon());
        var completed = table.Record<DungeonCompletedEvent>();
        await VentureAsync(table, table.Alice);

        await VentureAsync(table, table.Alice);

        Assert.Null(table.Alice.Venture.Current);
        Assert.Equal([Crypt], table.Alice.Venture.Completed);
        Assert.Single(completed);
    }

    // ── Completion (CR 704.5t, 309.6) ───────────────────────────────────

    [Fact]
    public async Task TheDungeonStaysWhileItsBottomRoomAbilityWaitsAndIsCompletedOnce()
    {
        using var table = ThreeSeats(HallsDungeon());
        await ToTheGalleryAsync(table, table.Alice);
        table.Script(table.Alice).QueueMode(0);
        await VentureAsync(table, table.Alice);
        var completed = table.Record<DungeonCompletedEvent>();
        var bolt = table.Place(table.Bob, "Lightning Bolt", ZoneType.Hand);
        var looks = 0;
        void CheckStillThere()
        {
            looks++;
            Assert.True(table.Alice.Venture.Current?.OnBottommostRoom);
            Assert.False(table.CheckStateBasedActions());
            Assert.Empty(table.Alice.Venture.Completed);
        }

        RespondAtPriority(table, table.Bob, context => TopIs(context, "Throne"), () =>
        {
            CheckStillThere();
            table.AddMana(table.Bob, "R");
            table.Script(table.Bob).QueueTargets([table.Alice]);
            AtPriority(table, table.Bob,
                after => bolt.Zone == ZoneType.Graveyard && TopIs(after, "Throne"), CheckStillThere);
            return new PriorityAction.CastSpell(bolt, []);
        });

        await VentureAsync(table, table.Alice);

        Assert.Equal(2, looks);
        Assert.Null(table.Alice.Venture.Current);
        Assert.Equal([Halls], table.Alice.Venture.Completed);
        var done = Assert.Single(completed);
        Assert.Same(table.Alice, done.Player);
        Assert.Equal(Halls, done.Dungeon.Definition.Name);
        // Entrance, Gallery, Left and Throne resolved, and Lightning Bolt.
        Assert.Equal(20 + 1 + 2 + 3 + 5 - 3, table.Alice.LifeTotal);
    }

    /// <summary>CR 704.5t — a countered room ability has left the stack too.</summary>
    [Fact]
    public async Task ADungeonWhoseBottomRoomAbilityIsCounteredIsCompleted()
    {
        using var table = ThreeSeats(HallsDungeon());
        await ToTheGalleryAsync(table, table.Alice);
        table.Script(table.Alice).QueueMode(0);
        await VentureAsync(table, table.Alice);
        var completed = table.Record<DungeonCompletedEvent>();
        var talesEnd = table.Place(table.Bob, "Tale's End", ZoneType.Hand);
        RespondAtPriority(table, table.Bob, context => TopIs(context, "Throne"), () =>
        {
            table.AddMana(table.Bob, "UU");
            table.Script(table.Bob).QueueTargets([table.Services.Stack.GetAll()[^1]]);
            return new PriorityAction.CastSpell(talesEnd, []);
        });

        await VentureAsync(table, table.Alice);

        Assert.Equal(ZoneType.Graveyard, talesEnd.Zone);
        // Entrance, Gallery and Left resolved; the Throne was countered.
        Assert.Equal(20 + 1 + 2 + 3, table.Alice.LifeTotal);
        Assert.Null(table.Alice.Venture.Current);
        Assert.Equal([Halls], table.Alice.Venture.Completed);
        Assert.Single(completed);
    }

    [Fact]
    public async Task VentureWhileTheBottomRoomAbilityIsOnTheStackCompletesAndEntersAgain()
    {
        using var table = ThreeSeats(HallsDungeon());
        await ToTheGalleryAsync(table, table.Alice);
        table.Script(table.Alice).QueueMode(0);
        await VentureAsync(table, table.Alice);
        var completed = table.Record<DungeonCompletedEvent>();
        Dungeon? first = null;
        AtPriority(table, table.Alice, context => TopIs(context, "Throne"), () =>
        {
            first = table.Alice.Venture.Current;
            PushVenture(table, table.Alice);
        });

        await VentureAsync(table, table.Alice);

        var second = Assert.IsType<Dungeon>(table.Alice.Venture.Current);
        Assert.NotSame(first, second);
        Assert.Equal(0, second.Room);
        Assert.Equal([Halls], table.Alice.Venture.Completed);
        Assert.Same(first, Assert.Single(completed).Dungeon);
        // The old Throne ability still resolves, after the new Entrance.
        Assert.Equal(20 + 1 + 2 + 3 + 5 + 1, table.Alice.LifeTotal);
    }

    [Fact]
    public async Task OneEffectThatVenturesTwiceFromNextToTheBottomCompletesOnceAndEntersAgain()
    {
        using var table = ThreeSeats(HallsDungeon());
        await ToTheGalleryAsync(table, table.Alice);
        table.Script(table.Alice).QueueMode(0);
        await VentureAsync(table, table.Alice);
        var completed = table.Record<DungeonCompletedEvent>();
        List<string?>? together = null;
        AtPriority(table, table.Bob, _ => table.Services.Stack.GetAll().Count == 2,
            () => together = [.. table.Services.Stack.GetAll().Select(RoomOf)]);

        await VentureAsync(table, table.Alice, times: 2);

        Assert.NotNull(together);
        Assert.Equal(["Entrance", "Throne"], together.Order());
        Assert.Single(completed);
        Assert.Equal([Halls], table.Alice.Venture.Completed);
        Assert.Equal(0, table.Alice.Venture.Current?.Room);
        Assert.Equal(20 + 1 + 2 + 3 + 5 + 1, table.Alice.LifeTotal);
    }

    // ── One dungeon each, each their own (CR 309.3, 309.7) ──────────────

    [Fact]
    public async Task EachSeatHasAtMostOneDungeonAndTheirMarkersMoveApart()
    {
        using var table = ThreeSeats(HallsDungeon(), CryptDungeon());
        table.Carol.Venture.SetOutsideTheGame([]);
        var moved = table.Record<VentureMarkerMovedEvent>();
        table.Script(table.Alice).QueueMode(0);
        table.Script(table.Bob).QueueMode(1);

        await VentureAsync(table, table.Alice);
        await VentureAsync(table, table.Bob);
        await VentureAsync(table, table.Carol);
        await VentureAsync(table, table.Alice);

        Assert.Equal((Halls, 1), Position(table.Alice));
        Assert.Equal((Crypt, 0), Position(table.Bob));
        Assert.Null(table.Carol.Venture.Current);
        Assert.Equal([table.Alice, table.Bob, table.Alice], moved.Select(e => e.Player));
        Assert.Equal(23, table.Alice.LifeTotal);
        Assert.Equal(27, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task OnlyVentureIntoUndercityEntersTheUndercity()
    {
        using var table = ThreeSeats(HallsDungeon(), DeepDungeon(), CryptDungeon());
        var asked = VentureQuestions(table);
        table.Script(table.Alice).QueueMode(1);

        await VentureAsync(table, table.Alice);
        await VentureAsync(table, table.Bob, VentureQuality.Undercity);

        Assert.Equal([Halls, Crypt], Assert.Single(asked));
        Assert.Equal((Crypt, 0), Position(table.Alice));
        Assert.Equal((Deep, 0), Position(table.Bob));
    }

    /// <summary>CR 701.49d: a player already in a dungeon ventures there, whatever the quality.</summary>
    [Fact]
    public async Task VentureIntoUndercityFromAnotherDungeonMovesInThatDungeon()
    {
        using var table = ThreeSeats(HallsDungeon(), DeepDungeon());
        await VentureAsync(table, table.Alice);

        await VentureAsync(table, table.Alice, VentureQuality.Undercity);

        Assert.Equal((Halls, 1), Position(table.Alice));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ASeatWithNoEligibleDungeonDoesNothingAndIsAskedNothing(bool intoUndercity, bool ownsUndercity)
    {
        var quality = intoUndercity ? VentureQuality.Undercity : VentureQuality.AnyDungeon;
        DungeonDefinition[] owned = intoUndercity ? [HallsDungeon()] : ownsUndercity ? [DeepDungeon()] : [];
        using var table = ThreeSeats(owned);
        var asked = VentureQuestions(table);
        var moved = table.Record<VentureMarkerMovedEvent>();

        await VentureAsync(table, table.Alice, quality);

        Assert.Empty(asked);
        Assert.Empty(moved);
        Assert.Null(table.Alice.Venture.Current);
        Assert.Equal(0, table.Alice.Venture.VenturesThisTurn);
        Assert.Equal(20, table.Alice.LifeTotal);
    }

    [Fact]
    public async Task VenturesAreCountedUntilTheNextTurn()
    {
        using var table = ThreeSeats(HallsDungeon());
        foreach (var player in table.Players) table.Place(player, "Forest", ZoneType.Library);

        await VentureAsync(table, table.Alice, times: 2);

        Assert.Equal(2, table.Alice.Venture.VenturesThisTurn);
        Assert.Equal(0, table.Bob.Venture.VenturesThisTurn);

        await table.RunTurnAsync(table.Bob);

        Assert.Equal(0, table.Alice.Venture.VenturesThisTurn);
        Assert.Equal((Halls, 1), Position(table.Alice));
    }

    // ── Leaving the game (CR 800.4a) ────────────────────────────────────

    [Fact]
    public async Task ALeavingPlayersDungeonAndRoomAbilityLeaveWithoutBeingCompleted()
    {
        using var table = ThreeSeats(HallsDungeon());
        await ToTheGalleryAsync(table, table.Bob);
        table.Script(table.Bob).QueueMode(0);
        await VentureAsync(table, table.Bob);
        var completed = table.Record<DungeonCompletedEvent>();
        var registered = table.Services.Triggers.RegisteredCount;
        AtPriority(table, table.Carol, context => TopIs(context, "Throne"),
            () => table.Game.Leave(table.Bob, LeaveReason.Conceded));

        await VentureAsync(table, table.Bob);

        Assert.True(table.Bob.HasLost);
        Assert.Null(table.Bob.Venture.Current);
        Assert.Empty(table.Bob.Venture.Completed);
        Assert.Empty(completed);
        Assert.Empty(table.Services.Stack.GetAll());
        Assert.Equal(26, table.Bob.LifeTotal);
        Assert.Equal(registered - HallsDungeon().Rooms.Count, table.Services.Triggers.RegisteredCount);

        // A player who has left ventures nothing (CR 800.4a).
        using (table.Game.EnterScope())
            await table.Game.VentureAsync(table.Bob, VentureQuality.AnyDungeon, default);

        Assert.Null(table.Bob.Venture.Current);
    }

    // ── Copies of a game ────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGameCompletesItsOwnDungeon(bool onStack)
    {
        using var table = ThreeSeats(HallsDungeon());
        await ToTheGalleryAsync(table, table.Alice);
        table.Script(table.Alice).QueueMode(0);
        await VentureAsync(table, table.Alice);
        using (table.Game.EnterScope())
        {
            await table.Game.VentureAsync(table.Alice, VentureQuality.AnyDungeon, default);
            if (onStack) table.Services.Triggers.PutPendingTriggersOnStack(table.Alice);
        }

        var original = Assert.IsType<Dungeon>(table.Alice.Venture.Current);
        var life = table.Alice.LifeTotal;
        var fork = SandboxGame.From(table.Players, new GameRandom(1),
            _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: onStack ? table.Services.Stack : null);
        var alice = fork.State.PlayerFor(table.Alice);
        var copy = Assert.IsType<Dungeon>(alice.Venture.Current);

        Assert.NotSame(original, copy);
        Assert.Equal(original.Id, copy.Id);
        Assert.Equal((Halls, 4), Position(alice));
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            await fork.Driver.PriorityRoundAsync();
        }

        Assert.Null(alice.Venture.Current);
        Assert.Equal([Halls], alice.Venture.Completed);
        Assert.Equal(life + 5, alice.LifeTotal);
        Assert.Same(original, table.Alice.Venture.Current);
        Assert.Equal(4, original.Room);
        Assert.Empty(table.Alice.Venture.Completed);
        Assert.Equal(life, table.Alice.LifeTotal);

        await table.ResolveAsync();

        Assert.Equal([Halls], table.Alice.Venture.Completed);
        Assert.Equal(life + 5, table.Alice.LifeTotal);
    }

    /// <summary>CR 309.4c — a venture in a copy of the game moves the copy's marker and triggers the
    /// copy's room ability once; the original game is untouched.</summary>
    [Fact]
    public async Task AVentureInACopyTriggersTheCopysRoomOnce()
    {
        using var table = ThreeSeats(HallsDungeon());
        await VentureAsync(table, table.Alice);
        var original = Assert.IsType<Dungeon>(table.Alice.Venture.Current);
        var pending = table.Services.Triggers.PendingCount;

        var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });
        var alice = fork.State.PlayerFor(table.Alice);
        var copy = Assert.IsType<Dungeon>(alice.Venture.Current);
        var triggers = fork.Game.Services.Triggers;
        var mark = triggers.PendingCount;
        using (fork.Game.EnterScope())
            await fork.Game.VentureAsync(alice, VentureQuality.AnyDungeon, default);

        var fired = Assert.Single(triggers.QueuedSince(mark));
        Assert.Same(copy, fired.Source);
        Assert.Same(alice, fired.Controller);
        Assert.Equal((Halls, 1), Position(alice));
        Assert.Equal(0, original.Room);
        Assert.Equal(pending, table.Services.Triggers.PendingCount);
    }

    // ── Scale ───────────────────────────────────────────────────────────

    /// <summary>Registrations are bounded by the dungeons in the game however often players venture:
    /// five seats, 200 ventures each, at most one set of room abilities per seat.</summary>
    [Fact]
    public async Task FiveSeatsVenturingTwoHundredTimesKeepOneSetOfRoomAbilitiesEach()
    {
        var game = Majik.Core.Game.GameBuilder.BuildDetached("A", "B", "C", "D", "E");
        var line = new DungeonDefinition("Line", false, [Room("a", 1), Room("b", 2), Room("c")]);
        foreach (var seat in game.Players) seat.Venture.SetOutsideTheGame([line]);
        using var scope = game.EnterScope();
        var before = game.Services.Triggers.RegisteredCount;
        var most = before;

        for (var i = 0; i < 200; i++)
            foreach (var seat in game.Players)
            {
                await game.VentureAsync(seat, VentureQuality.AnyDungeon, default);
                most = Math.Max(most, game.Services.Triggers.RegisteredCount);
            }

        Assert.Equal(before + game.Players.Count * line.Rooms.Count, most);
        Assert.All(game.Players, seat => Assert.Equal(66, seat.Venture.Completed.Count));
        // Every move triggered its room once; none has been put on the stack.
        Assert.Equal(game.Players.Count * 200, game.Services.Triggers.PendingCount);
    }

    // ── Definitions (CR 309.5) ──────────────────────────────────────────

    /// <summary>Regression guard: the venture function relies on exits leading down to one bottom room.</summary>
    [Theory]
    [Trait("Category", "Guard")]
    [InlineData("an exit upwards", new[] { 1 }, new[] { 0 }, new int[0])]
    [InlineData("two bottommost rooms", new[] { 1, 2 }, new int[0], new int[0])]
    [InlineData("an unreachable room", new[] { 2 }, new[] { 2 }, new int[0])]
    [InlineData("an exit to no room", new[] { 1 }, new[] { 3 }, new int[0])]
    public void ADefinitionThatIsNotADownwardDungeonIsRefused(string fault, int[] first, int[] second, int[] third)
    {
        Assert.Throws<ArgumentException>(() => new DungeonDefinition(fault, false,
            [Room("a", first), Room("b", second), Room("c", third)]));
    }

    /// <summary>Regression guard: room names identify rooms to the player who chooses.</summary>
    [Fact]
    [Trait("Category", "Guard")]
    public void ADefinitionWithTwoRoomsOfOneNameIsRefused() =>
        Assert.Throws<ArgumentException>(() => new DungeonDefinition("twins", false, [Room("a", 1), Room("a")]));

    private static DungeonRoomDefinition Room(string name, params int[] leadsTo) =>
        new(name, "Nothing.", leadsTo, [], _ => ValueTask.CompletedTask);

    private static (string?, int?) Position(Player player) =>
        (player.Venture.Current?.Definition.Name, player.Venture.Current?.Room);

    private static async Task ToTheGalleryAsync(TestGame table, Player player)
    {
        await VentureAsync(table, player);
        await VentureAsync(table, player);
    }
}
