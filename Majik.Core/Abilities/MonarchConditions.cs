using Majik.Core.Events;
using Majik.Core.Players;
using EngineGame = Majik.Core.Game.Game;

namespace Majik.Core.Abilities;

/// <summary>CR 726.1, 726.3, 726.5 — queries over a single game's monarch designation.</summary>
internal static class MonarchConditions
{
    internal static bool NoHolder(EngineGame game) => game.Monarch is null;

    internal static bool Holds(Player player) => player.Game?.Monarch == player;

    internal static bool OpponentHolds(Player player) => IsOpponent(player, player.Game?.Monarch);

    internal static bool HeldAsTurnBegan(Player player) => player.Game?.MonarchAtTurnStart == player;

    internal static bool IsOpponent(Player player, Player? other) =>
        player.Game is { } game && other is { HasLost: false } && other != player && other.Game == game;
}

internal enum MonarchChangeKind
{
    AnyChange,
    ControllerBecomes,
    OpponentBecomes,
}

/// <summary>CR 603.2, 726.3–4 — match the actual transition and bind its two participants.</summary>
internal sealed class MonarchChangeCondition(MonarchChangeKind kind) : ITriggerCondition
{
    public Type EventType => typeof(MonarchChangedEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability)
    {
        if (e is not MonarchChangedEvent change || ability is not TriggeredAbility trigger
            || !Matches(change, trigger.Controller))
            return false;

        trigger.BindMonarchChange(change);
        return true;
    }

    // A duration ending when somebody becomes monarch can use the same event test.
    internal bool Matches(MonarchChangedEvent change, Player controller) => kind switch
    {
        MonarchChangeKind.AnyChange => true,
        MonarchChangeKind.ControllerBecomes => change.NewMonarch == controller,
        MonarchChangeKind.OpponentBecomes => MonarchConditions.IsOpponent(controller, change.NewMonarch),
        _ => false,
    };
}
