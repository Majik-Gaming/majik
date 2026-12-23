using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class FlashbackDefCase : FrameCase<FlashbackDef>
{
    protected override FlashbackDef Make() => new(Seq.Of<CostDef>(new CostDef.Mana("{1}{U}"), new CostDef.Life(3)));

    protected override Shown<BuiltAbility> Built(FlashbackDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter),
            ("Flashback", Majik.Core.CardText.FlashbackKeywordFamily.Print(frame.Costs)!)));

    protected override Shown<CopySighting> OnACopy(FlashbackDef frame) =>
        Shown<CopySighting>.NoGeneratedCardYet("only instants and sorceries have flashback, and no card of them is copied as an object");
}
