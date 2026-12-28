using System.Collections.Immutable;
using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>
/// CR 121.2a, 616.1g. Settle replacements of an entire draw instruction's count before
/// its <see cref="DrawCardIntent"/> events. An effect that substitutes two draws for
/// each single draw applies to the individual events (CR 121.6), whereas "that many
/// plus one" applies here. Prohibitions on individual draws are checked as each occurs
/// (CR 121.2b, 614.17).
/// </summary>
public sealed record DrawCountIntent(Player Player, int Count) : IReplaceableEvent
{
    /// <summary>CR 121.2a, 614.5, 616.1g. The individual draws inherit the settled instruction's history.</summary>
    internal ImmutableArray<object> ReplacementHistory { get; init; }

    Player? IReplaceableEvent.AffectedPlayer => Player;

    string IReplaceableEvent.Outcome => Count > 0
        ? $"{Player.Name} draws {Count} card{(Count == 1 ? "" : "s")}"
        : $"{Player.Name} draws no cards";

    string IReplaceableEvent.CancelledOutcome => $"{Player.Name} draws no cards";

    int IReplaceableEvent.Preference => Count;
}
