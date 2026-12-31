using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// The dungeons the venture tests use (CR 309). Every room gains a distinct amount of life, so a
/// life total names the room abilities that resolved. A dungeon's resolve functions are shared by
/// every copy of a game, so they read only the resolution context.
/// </summary>
internal static class DungeonTestKit
{
    internal const string Halls = "Test Halls";
    internal const string Crypt = "Test Crypt";
    internal const string Deep = "Test Undercity";

    /// <summary>Entrance (+1) → Gallery (+2) → Left (+3) or Right (+1/+1 counter on target creature) → Throne (+5).</summary>
    internal static DungeonDefinition HallsDungeon() => new(Halls, IsUndercity: false, Rooms:
    [
        Gain("Entrance", 1, 1),
        Gain("Gallery", 2, 2, 3),
        Gain("Left", 3, 4),
        Counter("Right", 4),
        Gain("Throne", 5),
    ]);

    /// <summary>Door (+7) → Vault (+1/+1 counter on target creature), the bottommost room.</summary>
    internal static DungeonDefinition CryptDungeon() => new(Crypt, IsUndercity: false, Rooms:
    [
        Gain("Door", 7, 1),
        Counter("Vault"),
    ]);

    /// <summary>Only "venture into Undercity" enters it: Gate (+13) → Core (+17).</summary>
    internal static DungeonDefinition DeepDungeon() => new(Deep, IsUndercity: true, Rooms:
    [
        Gain("Gate", 13, 1),
        Gain("Core", 17),
    ]);

    private static DungeonRoomDefinition Gain(string name, int life, params int[] leadsTo) =>
        new(name, $"You gain {life} life.", leadsTo, [], context =>
        {
            Fx.GainLife(context.Controller, life);
            return ValueTask.CompletedTask;
        });

    private static DungeonRoomDefinition Counter(string name, params int[] leadsTo) =>
        new(name, "Put a +1/+1 counter on target creature.", leadsTo,
            [TargetRequest.For(TargetSpec.Creature())], context =>
            {
                if (context.ChosenTargets is [[Permanent { Zone: ZoneType.Battlefield } creature, ..], ..])
                    CountersService.Add(creature, CounterType.PlusOnePlusOne, 1,
                        ResolvingGame.Replacements(context, null), ResolvingGame.EventBus(context, null));
                return ValueTask.CompletedTask;
            });

    internal static TestGame ThreeSeats(params DungeonDefinition[] owned)
    {
        var table = new TestGame(carol: new());
        table.SetTurn(table.Alice);
        foreach (var player in table.Players) player.Venture.SetOutsideTheGame(owned);
        return table;
    }

    /// <summary>An effect that has its controller venture <paramref name="times"/> times.</summary>
    internal static IEffect VentureEffect(VentureQuality quality = VentureQuality.AnyDungeon, int times = 1) =>
        new Effect("Venture", async context =>
        {
            for (var i = 0; i < times; i++)
                await context.Controller.Game!.VentureAsync(context.Controller, quality, context.Ct);
        });

    /// <summary>Put a spell that ventures on the stack for <paramref name="player"/>.</summary>
    internal static void PushVenture(TestGame table, Player player,
        VentureQuality quality = VentureQuality.AnyDungeon, int times = 1) =>
        table.PushSpell(player, new Instant("Venture", "0"), VentureEffect(quality, times));

    internal static async Task VentureAsync(TestGame table, Player player,
        VentureQuality quality = VentureQuality.AnyDungeon, int times = 1)
    {
        PushVenture(table, player, quality, times);
        await table.ResolveAsync();
    }

    /// <summary>Run <paramref name="act"/> the first time <paramref name="player"/> has priority and
    /// <paramref name="when"/> holds, then pass.</summary>
    internal static void AtPriority(TestGame table, Player player, Func<GameContext, bool> when, Action act) =>
        RespondAtPriority(table, player, when, () =>
        {
            act();
            return PriorityAction.Pass;
        });

    /// <summary>The first time <paramref name="player"/> has priority and <paramref name="when"/> holds,
    /// do what <paramref name="act"/> returns.</summary>
    internal static void RespondAtPriority(TestGame table, Player player, Func<GameContext, bool> when,
        Func<PriorityAction> act)
    {
        void Arm() => table.Script(player).QueuePriorityAt(StepStateType.PreCombatMain, context =>
        {
            if (when(context)) return act();
            Arm();
            return PriorityAction.Pass;
        });
        Arm();
    }

    /// <summary>The name of the room whose ability <paramref name="item"/> is, else null.</summary>
    internal static string? RoomOf(object item) =>
        item is TriggeredAbility { Source: Dungeon dungeon } ability
            ? dungeon.Definition.Rooms[dungeon.RoomAbilities.ToList().FindIndex(a => a.Condition.Equals(ability.Condition))].Name
            : null;

    internal static bool TopIs(GameContext context, string room) =>
        context.Stack.GetAll().LastOrDefault() is { } top && RoomOf(top) == room;

    /// <summary>The options of every venture question asked from now on.</summary>
    internal static List<string[]> VentureQuestions(TestGame table)
    {
        var asked = new List<string[]>();
        table.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is ChooseOption { Context.Reason: DecisionReason.Venture } choice)
                asked.Add(choice.Context.Prompt.StartsWith("Choose a dungeon", StringComparison.Ordinal)
                    ? [.. choice.Options.Select(option => option.Split(" — ", 2, StringSplitOptions.None)[0])]
                    : [.. choice.Options]);
        };
        return asked;
    }
}
