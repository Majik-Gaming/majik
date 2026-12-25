using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Game;

public sealed partial class Game
{
    private HashSet<Player>? _barredFromMonarch;
    private PlayerDesignation? _monarch;

    /// <summary>CR 726.1, 726.3. The one player who is the monarch, if any.</summary>
    public Player? Monarch => _monarch?.Holder;

    private PlayerDesignation MonarchDesignation => _monarch ??= new(this, new(
        InherentTriggers: holder =>
            [MonarchTriggers.EndStepDraw(holder), MonarchTriggers.CombatDamageTransfer(holder)],
        CanHold: CanBecomeMonarch,
        AnnounceChange: (previous, next) =>
            Services.EventBus.Publish(new MonarchChangedEvent(previous, next)),
        AnnounceRetake: null)); // CR 603.2e

    internal Player? MonarchAtTurnStart { get; private set; }

    internal void RecordMonarchAtTurnStart() => MonarchAtTurnStart = Monarch;

    /// <summary>
    /// CR 726.3, 603.2e, 101.2. Returns true only if this player becomes the monarch.
    /// Called on the game flow.
    /// </summary>
    public bool BecomeMonarch(Player player) => MonarchDesignation.Give(player);

    internal void PreventBecomingMonarchThisTurn(Player player)
    {
        RequireSeated(player);
        if (!player.HasLost) (_barredFromMonarch ??= []).Add(player);
    }

    internal void ExpireMonarchRestrictions() => _barredFromMonarch?.Clear();

    private bool CanBecomeMonarch(Player player) =>
        !player.HasLost && _barredFromMonarch?.Contains(player) != true;

    private void RestoreMonarch(Game source, ClonedGame copy)
    {
        if (source.MonarchAtTurnStart is { } turnHolder)
            MonarchAtTurnStart = copy.PlayerMap.GetValueOrDefault(turnHolder);
        if (source._monarch is { } designation) MonarchDesignation.RestoreFrom(designation, copy);
        if (source._barredFromMonarch is not { Count: > 0 } barred) return;
        foreach (var player in barred)
            if (copy.PlayerMap.TryGetValue(player, out var copiedPlayer))
                (_barredFromMonarch ??= []).Add(copiedPlayer);
    }
}
