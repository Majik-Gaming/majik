using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>A discard whose card has a printed cast permission (CR 702.35, 702.187).</summary>
internal sealed record DiscardCastMove : ZoneMoveIntent
{
    private DiscardCastMove(ZoneMoveIntent original, ManaCost? madnessPrice, bool mayhem) : base(original)
    {
        MadnessPrice = madnessPrice;
        Mayhem = mayhem;
    }

    internal ManaCost? MadnessPrice { get; }
    internal bool Mayhem { get; }
    internal bool ExiledByMadness { get; init; }

    internal static ZoneMoveIntent WithPermission(ZoneMoveIntent move) =>
        move.Card is Card card && (card.PrintedMadnessCost is not null || card.PrintedMayhem is not null)
            ? new DiscardCastMove(move, card.PrintedMadnessCost, card.PrintedMayhem is not null)
            : move;

    internal static readonly IReplacementEffect<ZoneMoveIntent> ExileForMadness = new LambdaReplacement<ZoneMoveIntent>(
        static (move, _) => move is DiscardCastMove { ToZone: ZoneType.Graveyard, MadnessPrice: not null },
        static (move, _) => (DiscardCastMove)move with { ToZone = ZoneType.Exile, ExiledByMadness = true },
        tag: "Madness");

    internal void Arrived(Card card, Player discarder)
    {
        if (ZoneType.Exile == ToZone && ExiledByMadness)
            Keywords.Madness.Trigger(card.Owner ?? discarder, card, MadnessPrice!);
        if (ZoneType.Graveyard == ToZone && Mayhem && ReferenceEquals(card.Owner, discarder)
            && discarder.Game is { } game)
            card.NoteMayhemDiscard(game.TurnNumber);
    }
}
