using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OptionalCastPriceCase : FrameCase<OptionalCastPriceDef>
{
    protected override OptionalCastPriceDef Make() => new(OptionalPriceKind.Buyback, Seq.Of<CostDef>(new CostDef.Mana("{3}")));

    protected override Shown<BuiltAbility> Built(OptionalCastPriceDef frame)
    {
        var keyword = frame.Kind.ToString();
        var parameter = OptionalCastPriceFamily.Print(frame)[keyword.Length..].TrimStart().TrimEnd('.');
        return Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), (keyword, parameter)));
    }

    protected override Shown<CopySighting> OnACopy(OptionalCastPriceDef frame) =>
        Shown<CopySighting>.NoGeneratedCardYet("CR 707.10: the optional prices belong to instants and sorceries, copied as spells.");
}

internal sealed class RandomDiscardCase : RecordCase<CostDef.RandomDiscard>
{
    protected override CostDef.RandomDiscard Make() => new(1);
}
