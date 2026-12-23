using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class KickerDefCase : FrameCase<KickerDef>
{
    private static readonly CopyReading Marker = new("its kicker keyword",
        (copy, _) => copy.HasEffectiveKeyword("Kicker") ? ["Kicker"] : [], eachOnce: true);

    protected override KickerDef Make() => new("{3}");

    protected override Shown<BuiltAbility> Built(KickerDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), ("Kicker", frame.ManaText)));

    protected override Shown<CopySighting> OnACopy(KickerDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Marker, "Kicker"));
}

internal sealed class SourceWasKickedCase : RecordCase<ConditionDef.SourceWasKicked>
{
    protected override ConditionDef.SourceWasKicked Make() => new("Cast Fixture");
}

internal sealed class CreateNamedLegendaryFlyingTokenCase : RecordCase<EffectDef.CreateNamedLegendaryFlyingToken>
{
    protected override EffectDef.CreateNamedLegendaryFlyingToken Make() => new("Token Fixture", 4, 4, ManaColor.Red, CardSubtype.Dragon);
}
