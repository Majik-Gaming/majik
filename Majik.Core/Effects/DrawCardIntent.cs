using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>A replacement that can save a player from a draw from an empty library (CR 614.11, 704.5b).</summary>
public interface ISavesFromEmptyLibrary
{
    /// <summary>Forecast with an empty library even if cards remain now. Check the source and other
    /// conditions in the current position.</summary>
    bool Saves(Player player);
}

/// <summary>
/// CR 614 / CR 121 — "would draw a card" intent. <see cref="Primitives.Fx.DrawCardsAsync"/>
/// builds one of these per individual draw and routes it through the
/// drawing player's attached <see cref="ReplacementBus"/> (when present)
/// before mutating the library / hand. Replacement effects can:
/// <list type="bullet">
///   <item>cancel the draw outright (return <c>null</c>) — Dredge (CR 702.52),
///         "instead reveal the top card and ..." replacements, etc.;</item>
///   <item>redirect the draw to a different player (future — Alms Collector
///         style replacements);</item>
///   <item>let it through unchanged (the bus returns the same intent and
///         the caller commits the draw normally).</item>
/// </list>
/// Players without an attached bus continue to draw by the direct path —
/// every pre-existing caller of <see cref="Primitives.Fx.DrawCardsAsync"/> works
/// unchanged in the unwired posture (the intent is only constructed when
/// <see cref="Player.Replacements"/> is non-null).
/// </summary>
public sealed record DrawCardIntent(Player Player) : IReplaceableEvent
{
    /// <summary>How many draws of the same instruction come before this one. Only a question asked before anything is
    /// drawn sets it (CR 121.2b); a real draw follows the ones already counted.</summary>
    public int Ahead { get; init; }

    Player? IReplaceableEvent.AffectedPlayer => Player;

    string IReplaceableEvent.Outcome => $"{Player.Name} draws a card";

    string IReplaceableEvent.CancelledOutcome => $"{Player.Name} does not draw";

    int IReplaceableEvent.Preference => 0;
}
