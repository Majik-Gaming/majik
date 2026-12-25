using Majik.Core.Abilities;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;

namespace Majik.Core.Game;

/// <summary>What sets one player designation apart from another.</summary>
/// <param name="InherentTriggers">The source-free abilities the holder controls
/// (CR 726.2, 727.2).</param>
/// <param name="CanHold">Whether this player can take the designation now.</param>
/// <param name="AnnounceChange">Publishes the change of holder; the new holder is
/// null when nobody can take it over.</param>
/// <param name="AnnounceRetake">Publishes the holder taking it again (CR 727.5);
/// null where that is not an event (CR 603.2e).</param>
internal sealed record DesignationRules(
    Func<Player, IReadOnlyList<TriggeredAbility>> InherentTriggers,
    Func<Player, bool> CanHold,
    Action<Player?, Player?> AnnounceChange,
    Action<Player>? AnnounceRetake);

/// <summary>A designation at most one player holds at a time: the monarch
/// (CR 726) and the initiative (CR 727).</summary>
internal sealed class PlayerDesignation(Game game, DesignationRules rules)
{
    private IReadOnlyList<TriggeredAbility> _inherent = [];

    /// <summary>CR 726.3, 727.3. <see cref="Set"/> is the only writer.</summary>
    internal Player? Holder { get; private set; }

    /// <summary>CR 726.3, 727.5. True if this player takes the designation.
    /// Called on the game flow.</summary>
    internal bool Give(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!ReferenceEquals(player.Game, game) || !rules.CanHold(player)) return false;

        // CR 104.1. The last remaining player has already won.
        var opposed = false;
        foreach (var seat in game.Players)
        {
            if (!ReferenceEquals(seat, player) && !seat.HasLost)
            {
                opposed = true;
                break;
            }
        }
        if (!opposed) return false;

        if (!ReferenceEquals(player, Holder))
        {
            Set(player, announce: true);
            return true;
        }
        if (rules.AnnounceRetake is not { } retake) return false;
        using var scope = game.EnterScope();
        retake(player);
        return true;
    }

    // CR 726.4, 727.4. Record has marked the entire batch. Install the successor
    // and match the change while the departing objects are still in their zones.
    internal void PassOnDeparture(Player? turnSeat)
    {
        if (Holder is not { HasLost: true } leaving) return;

        if (turnSeat is { } active && rules.CanHold(active))
        {
            Set(active, announce: true);
            return;
        }

        // Before the first turn, start after the leaving holder's seat.
        var turnOrder = ApnapOrdering.Players(game.Players, turnSeat ?? leaving);
        for (var offset = 1; offset < turnOrder.Count; offset++)
        {
            var next = turnOrder[offset];
            if (!rules.CanHold(next)) continue;
            Set(next, announce: true);
            return;
        }
        Set(null, announce: true);
    }

    /// <summary>Give a game copy's own player the designation, announcing nothing.</summary>
    internal void RestoreFrom(PlayerDesignation source, ClonedGame copy)
    {
        if (source.Holder is { } holder && copy.PlayerMap.TryGetValue(holder, out var copiedHolder))
            Set(copiedHolder, announce: false);
    }

    private void Set(Player? next, bool announce)
    {
        var previous = Holder;
        if (ReferenceEquals(previous, next)) return;
        Holder = next;

        using var scope = game.EnterScope();
        // CR 726.2, 727.2, 113.7a. A change retires the old holder's listeners.
        // Firings already waiting or on the stack keep their controller.
        var triggers = game.Services.Triggers;
        foreach (var ability in _inherent)
        {
            triggers.RetireTriggeredAbility(ability);
            game.Services.Wiring.Remove(ability);
        }
        _inherent = next is null ? [] : rules.InherentTriggers(next);
        foreach (var ability in _inherent)
        {
            // #5823 — a copy of the game gives its holder their own (RestoreFrom).
            game.Services.Wiring.Add(ability);
            triggers.RegisterTriggeredAbility(ability);
        }

        // CR 726.5. Invalidate cached characteristics and settle ability grants
        // before observers and triggers read the new designation.
        game.Services.Effects.BumpGeneration();
        if (announce) rules.AnnounceChange(previous, next);
    }
}
