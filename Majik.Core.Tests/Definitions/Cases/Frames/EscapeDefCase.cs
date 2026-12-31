using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EscapeDefCase : FrameCase<EscapeDef>
{
    // CR 702.138a, 707.2: the copy has the keyword; the physical card supplies its graveyard cast cost.
    private static readonly CopyReading Marker = new("its Escape keyword",
        (copy, _) => copy.HasEffectiveKeyword(EscapeDef.KeywordName) ? [EscapeDef.KeywordName] : [], eachOnce: true);

    protected override EscapeDef Make() => new("{3}{B}", 5);

    internal override IEnumerable<object> Different() => [new EscapeDef("{B}", 5), new EscapeDef("{3}{B}", 4)];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EscapeDef("{3}{B}", 1))];

    protected override Shown<BuiltAbility> Built(EscapeDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter),
            (EscapeDef.KeywordName, frame.Cost)));

    protected override Shown<CopySighting> OnACopy(EscapeDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Marker, EscapeDef.KeywordName));
}
