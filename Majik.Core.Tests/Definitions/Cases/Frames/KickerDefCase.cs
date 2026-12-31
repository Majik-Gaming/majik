using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class KickerDefCase : FrameCase<KickerDef>
{
    private static readonly CopyReading Marker = new("its kicker keyword",
        (copy, _) => new[] { "Kicker", "Multikicker" }.Where(copy.HasEffectiveKeyword), eachOnce: true);

    protected override KickerDef Make() => new("{3}");

    protected override Shown<BuiltAbility> Built(KickerDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), (frame.KeywordName, frame.ManaText)));

    protected override Shown<CopySighting> OnACopy(KickerDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Marker, frame.KeywordName));
}

internal sealed class SourceWasKickedCase : RecordCase<ConditionDef.SourceWasKicked>
{
    protected override ConditionDef.SourceWasKicked Make() => new("Cast Fixture");
}
