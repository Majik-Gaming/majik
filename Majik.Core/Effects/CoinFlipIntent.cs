using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Effects;

public enum CoinFace { Heads, Tails }

/// <summary>A logical flip before its call, replacement outcomes, or random draws (CR 705.1–3, 614.5).</summary>
public sealed record CoinFlipIntent(Player Flipper, int Index, bool Called,
    Player? AssociatedPlayer = null, ObjectRef? AssociatedObject = null) : IReplaceableEvent
{
    /// <summary>Each doubling replaces each live coin with a pair from which one is kept.</summary>
    public int PhysicalCount { get; private init; } = 1;

    public CoinFlipIntent DoublePhysicalCoins() => this with { PhysicalCount = checked(2 * PhysicalCount) };

    public CoinFace? ForcedFace { get; init; }
    public bool? ForcedWin { get; init; }

    Player? IReplaceableEvent.AffectedPlayer => Flipper;
    string IReplaceableEvent.Outcome => $"{Flipper.Name} flips {PhysicalCount} for coin {Index + 1}"
        + (ForcedFace is { } face ? $"; result {face}" : "")
        + (ForcedWin is { } won ? won ? "; wins" : "; loses" : "");
    string IReplaceableEvent.CancelledOutcome => $"{Flipper.Name} does not flip coin {Index + 1}";
    int IReplaceableEvent.Preference => 0;
}

/// <summary>One retained result. An uncalled flip normally has neither a winner nor a loser (CR 705.2–3).</summary>
internal readonly record struct CoinFlipResult(CoinFlipIntent Intent, CoinFace? Call, CoinFace Face, bool? Won);
