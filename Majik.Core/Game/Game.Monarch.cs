using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;

namespace Majik.Core.Game;

public sealed partial class Game
{
    private HashSet<Player>? _barredFromMonarch;
    private Player? _monarchTurnSeat;
    private TriggeredAbility? _monarchEndStepDraw;
    private TriggeredAbility? _monarchCombatDamageTransfer;

    /// <summary>CR 724.1, 724.3. The one player who is the monarch, if any.</summary>
    public Player? Monarch { get; private set; }

    internal Player? MonarchAtTurnStart { get; private set; }

    internal void RecordMonarchAtTurnStart() => MonarchAtTurnStart = Monarch;

    /// <summary>
    /// CR 724.3, 603.2e, 101.2. Returns true only if this player becomes the monarch.
    /// Called on the game flow.
    /// </summary>
    public bool BecomeMonarch(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!ReferenceEquals(player.Game, this) || ReferenceEquals(player, Monarch) || !CanBecomeMonarch(player))
            return false;

        // CR 104.1. The last remaining player has already won.
        foreach (var seat in Players)
        {
            if (!ReferenceEquals(seat, player) && !seat.HasLost)
            {
                SetMonarch(player);
                return true;
            }
        }
        return false;
    }

    internal void PreventBecomingMonarchThisTurn(Player player)
    {
        RequireSeated(player);
        if (!player.HasLost) (_barredFromMonarch ??= []).Add(player);
    }

    internal void ExpireMonarchRestrictions() => _barredFromMonarch?.Clear();

    // CR 800.4j. Retain the turn's seat even after the player leaves and
    // the turn continues with no active player.
    internal void SetMonarchTurnSeat(Player player) => _monarchTurnSeat = player;

    private bool CanBecomeMonarch(Player player) =>
        !player.HasLost && _barredFromMonarch?.Contains(player) != true;

    private void SetMonarch(Player? next, bool announce = true)
    {
        var previous = Monarch;
        if (ReferenceEquals(previous, next)) return;
        Monarch = next;

        using var scope = EnterScope();
        // CR 724.2, 113.7a. A change retires the old holder's listeners.
        // Firings already waiting or on the stack keep their controller.
        var triggers = Services.Triggers;
        if (_monarchEndStepDraw is { } draw) triggers.RetireTriggeredAbility(draw);
        if (_monarchCombatDamageTransfer is { } transfer) triggers.RetireTriggeredAbility(transfer);
        _monarchEndStepDraw = next is null ? null : MonarchTriggers.EndStepDraw(next);
        _monarchCombatDamageTransfer = next is null ? null : MonarchTriggers.CombatDamageTransfer(next);
        if (_monarchEndStepDraw is { } futureDraw) triggers.RegisterTriggeredAbility(futureDraw);
        if (_monarchCombatDamageTransfer is { } futureTransfer) triggers.RegisterTriggeredAbility(futureTransfer);

        // CR 724.5. Invalidate cached characteristics and settle ability grants
        // before observers and triggers read the new designation.
        Services.Effects.BumpGeneration();
        if (announce) Services.EventBus.Publish(new MonarchChangedEvent(previous, next));
    }

    // CR 724.4. Record has marked the entire batch. Install the successor and
    // match the change while the departing objects are still in their zones.
    private void PassMonarchOnDeparture()
    {
        if (Monarch is not { HasLost: true } leaving) return;

        if (_monarchTurnSeat is { } active && CanBecomeMonarch(active))
        {
            SetMonarch(active);
            return;
        }

        // Before the first turn, start after the leaving monarch's seat.
        var turnOrder = ApnapOrdering.Players(Players, _monarchTurnSeat ?? leaving);
        for (var offset = 1; offset < turnOrder.Count; offset++)
        {
            var next = turnOrder[offset];
            if (!CanBecomeMonarch(next)) continue;
            SetMonarch(next);
            return;
        }
        SetMonarch(null);
    }

    internal void RestoreMonarch(Game source, ClonedGame copy)
    {
        if (source.MonarchAtTurnStart is { } turnHolder)
            MonarchAtTurnStart = copy.PlayerMap.GetValueOrDefault(turnHolder);
        if (source.Monarch is { } holder && copy.PlayerMap.TryGetValue(holder, out var copiedHolder))
            SetMonarch(copiedHolder, announce: false);
        if (source._monarchTurnSeat is { } turnSeat && copy.PlayerMap.TryGetValue(turnSeat, out var copiedTurnSeat))
            SetMonarchTurnSeat(copiedTurnSeat);
        if (source._barredFromMonarch is not { Count: > 0 } barred) return;
        foreach (var player in barred)
            if (copy.PlayerMap.TryGetValue(player, out var copiedPlayer))
                (_barredFromMonarch ??= []).Add(copiedPlayer);
    }
}
