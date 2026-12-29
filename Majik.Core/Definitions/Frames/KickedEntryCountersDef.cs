using Majik.Core.Counters;

namespace Majik.Core.Definitions;

/// <summary>"If [this] was kicked, it enters with [Count] +1/+1 counters on it[ and with Keyword]." One replacement of
/// this entry gives both (CR 614.1c), for the permanent the kicked spell became (CR 702.33d, 702.33e).
/// <paramref name="LinkedCardName"/> is the card whose kicker the line refers to.</summary>
internal sealed record KickedEntryCountersDef(int Count, string? GrantedKeyword, string LinkedCardName) : FrameDef
{
    public int Count { get; } = Count > 0 ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

    internal override void Materialize(FrameBuildContext context) =>
        new OwnEntryCountersDef(CounterType.PlusOnePlusOne, QuantityDef.Of(Count),
            new ConditionDef.CountAtLeast(new QuantityDef.CastCount(QuantityDef.CastFact.Kicks,
                LinkedCardName: LinkedCardName), 1), GrantedKeyword: GrantedKeyword).Materialize(context);
}
