using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>"If [this] was kicked, it enters with [Count] +1/+1 counters on it[ and with Keyword]." One replacement of
/// this entry gives both (CR 614.1c), for the permanent the kicked spell became (CR 702.33d, 702.33e).
/// <paramref name="LinkedCardName"/> is the card whose kicker the line refers to.</summary>
internal sealed record KickedEntryCountersDef(int Count, string? GrantedKeyword, string LinkedCardName) : FrameDef
{
    public int Count { get; } = Count > 0 ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

    private bool Kicked(object? entering) =>
        entering is Card { WasKicked: true } card && card.PrintedName == LinkedCardName;

    internal override void Materialize(FrameBuildContext context) =>
        context.Replace(new EntersWithCountersReplacement(context.Card, _ => CounterType.PlusOnePlusOne,
            intent => Kicked(intent.Card) ? Count : 0) { AndKeyword = GrantedKeyword });
}
