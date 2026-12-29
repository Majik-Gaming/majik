using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DiscardCastDefCase : FrameCase<DiscardCastDef>
{
    protected override DiscardCastDef Make() => new(DiscardCastKind.Madness, new CostDef.Mana("{R}"));

    protected override Shown<BuiltAbility> Built(DiscardCastDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter),
            (frame.Kind.ToString(), frame.Price.Cost)));

    protected override Shown<CopySighting> OnACopy(DiscardCastDef frame) =>
        Shown<CopySighting>.Nothing("CR 400.7, 702.35 and 702.187: a permanent's copy effect does not follow it to hand or graveyard");
}
