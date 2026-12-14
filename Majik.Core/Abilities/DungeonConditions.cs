using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>CR 309.7 — what card abilities ask about the dungeons a player has completed.</summary>
internal static class DungeonConditions
{
    /// <summary>"If you've completed a dungeon".</summary>
    internal static bool CompletedAny(Player player) => player.Venture.Completed.Count > 0;

    /// <summary>"If you've completed Tomb of Annihilation".</summary>
    internal static bool Completed(Player player, string dungeon) =>
        player.Venture.Completed.Contains(dungeon, StringComparer.Ordinal);

    /// <summary>"Each differently named dungeon you've completed".</summary>
    internal static int DifferentlyNamedCompleted(Player player) =>
        player.Venture.Completed.Distinct(StringComparer.Ordinal).Count();
}

/// <summary>CR 309.7 — "whenever you complete a dungeon".</summary>
internal sealed class DungeonCompletedCondition : ITriggerCondition
{
    public Type EventType => typeof(DungeonCompletedEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is DungeonCompletedEvent completed && ReferenceEquals(completed.Player, ability.Controller);
}
