using Majik.Core.Decisions;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Game;

/// <summary>What a player is told to venture into (CR 701.49, 701.49d).</summary>
internal enum VentureQuality
{
    /// <summary>"Venture into the dungeon".</summary>
    AnyDungeon,

    /// <summary>"Venture into Undercity".</summary>
    Undercity,
}

public partial class Game
{
    /// <summary>
    /// CR 701.49 — <paramref name="player"/> ventures into the dungeon. The one way a venture marker
    /// moves and a dungeon enters the game.
    /// </summary>
    internal async ValueTask VentureAsync(Player player, VentureQuality quality, CancellationToken ct)
    {
        RequireSeated(player);
        if (!MayVenture(player)) return;
        var venture = player.Venture;
        var dungeon = venture.Current;
        if (dungeon is null)
        {
            // CR 701.49a.
            if (!await EnterDungeonAsync(player, quality, ct).ConfigureAwait(false)) return;
        }
        else if (dungeon.OnBottommostRoom)
        {
            // CR 701.49c — complete it and venture anew.
            Services.EventBus.Publish(CompleteDungeon(player, dungeon));
            if (!await EnterDungeonAsync(player, quality, ct).ConfigureAwait(false)) return;
        }
        else
        {
            // CR 701.49b, 701.49d — down one room of the dungeon the player is in, whatever the quality.
            var rooms = dungeon.Definition.Rooms;
            var exits = rooms[dungeon.Room].LeadsTo;
            var chosen = 0;
            if (exits.Count > 1)
            {
                chosen = await Services.Decisions.RoomAsync(player, Services.Triggers.ReturnView?.Invoke(player),
                    exits.Select(i => rooms[i]).ToArray(), ct).ConfigureAwait(false);
                // The player may have left while they were asked (CR 800.4a).
                if (player.HasLost || !ReferenceEquals(venture.Current, dungeon)) return;
            }

            MoveVentureMarker(player, dungeon, exits[chosen]);
        }

        venture.VenturesThisTurn++;
    }

    // CR 101.2: a venture limit also applies to an instruction to venture into Undercity.
    internal bool MayVenture(Player player) => !player.HasLost
        && (player.Venture.VenturesThisTurn == 0 || !Services.Effects.LimitsVentures(player));

    /// <summary>
    /// CR 309.7, 704.5t — <paramref name="player"/> completes <paramref name="dungeon"/>: it leaves
    /// the game. Its room abilities that have triggered still resolve (CR 113.7a). The caller
    /// publishes the returned event.
    /// </summary>
    internal DungeonCompletedEvent CompleteDungeon(Player player, Dungeon dungeon)
    {
        foreach (var ability in dungeon.RoomAbilities) Services.Triggers.RetireTriggeredAbility(ability);
        player.Venture.Current = null;
        var firstCompletion = player.Venture.Completed.Count == 0;
        player.Venture.AddCompleted(dungeon.Definition.Name);
        if (firstCompletion) Services.Effects.PlayerFactsChanged(Effects.GrantMutation.Dungeon);
        return new DungeonCompletedEvent(player, dungeon);
    }

    /// <summary>CR 800.4a — a leaving player's dungeon leaves with them. It is not completed.</summary>
    private void RemoveDungeonOfLeavingPlayer(Player player)
    {
        if (player.Venture.Current is not { } dungeon) return;
        foreach (var ability in dungeon.RoomAbilities) Services.Triggers.UnregisterTriggeredAbility(ability);
        player.Venture.Current = null;
    }

    // CR 309.2, 309.4a, 701.49a — the player chooses a dungeon they own, puts it into the command zone
    // and puts their marker on its topmost room.
    private async ValueTask<bool> EnterDungeonAsync(Player player, VentureQuality quality, CancellationToken ct)
    {
        var owned = player.Venture.OutsideTheGame
            .Where(d => d.IsUndercity == (quality == VentureQuality.Undercity))
            .ToArray();
        if (owned.Length == 0) return false;
        var chosen = 0;
        if (owned.Length > 1)
        {
            chosen = await Services.Decisions.DungeonAsync(player, Services.Triggers.ReturnView?.Invoke(player),
                owned, ct).ConfigureAwait(false);
            if (player.HasLost || player.Venture.Current is not null) return false;
        }

        var dungeon = new Dungeon(owned[chosen], player);
        player.Venture.Current = dungeon;
        foreach (var ability in dungeon.RoomAbilities) Services.Triggers.RegisterTriggeredAbility(ability);
        MoveVentureMarker(player, dungeon, 0);
        return true;
    }

    private void MoveVentureMarker(Player player, Dungeon dungeon, int room)
    {
        dungeon.MoveTo(room);
        Services.EventBus.Publish(new VentureMarkerMovedEvent(player, dungeon, room));
    }
}
