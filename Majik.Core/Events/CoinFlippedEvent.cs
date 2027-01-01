using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>One public, retained coin flip, after all replacements and choices (CR 705.1–3).</summary>
public sealed class CoinFlippedEvent : GameEvent
{
    internal CoinFlippedEvent(long batch, CoinFlipResult result, bool firstInBatch, bool firstThisTurn)
    {
        Batch = batch;
        Index = result.Intent.Index;
        Flipper = result.Intent.Flipper;
        Call = result.Call;
        Face = result.Face;
        Won = result.Won;
        FirstInBatch = firstInBatch;
        FirstThisTurn = firstThisTurn;
    }

    public long Batch { get; }
    public int Index { get; }
    public Player Flipper { get; }
    public CoinFace? Call { get; }
    public CoinFace Face { get; }
    public bool? Won { get; }

    /// <summary>Whether this is the first retained result for this flipper in the batch.</summary>
    public bool FirstInBatch { get; }

    /// <summary>Whether the flipper had yet to flip any coin this turn before this batch.</summary>
    public bool FirstThisTurn { get; }
}
