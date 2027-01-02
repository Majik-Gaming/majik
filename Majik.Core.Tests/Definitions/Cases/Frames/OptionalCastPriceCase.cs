using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class OptionalCastPriceCase : FrameCase<OptionalCastPriceDef>
{
    protected override OptionalCastPriceDef Make() => new(OptionalPriceKind.Buyback, Seq.Of<CostDef>(new CostDef.Mana("{3}")));

    protected override Shown<BuiltAbility> Built(OptionalCastPriceDef frame)
    {
        if (frame.Kind == OptionalPriceKind.Additional)
            return Shown<BuiltAbility>.Nothing("CR 118.8: the spell resolver binds the optional payment.");

        var keyword = frame.Kind.ToString();
        var parameter = OptionalCastPriceFamily.Print(frame)[keyword.Length..].TrimStart().TrimEnd('.');
        return Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter), (keyword, parameter)));
    }

    private static readonly CopyReading Bargain = new("its bargain keyword",
        (copy, _) => new[] { "Bargain" }.Where(copy.HasEffectiveKeyword), eachOnce: true);

    protected override Shown<CopySighting> OnACopy(OptionalCastPriceDef frame) => frame.Kind == OptionalPriceKind.Bargain
        ? Shown<CopySighting>.Of(new CopySighting(Bargain, "Bargain"))
        : Shown<CopySighting>.NoGeneratedCardYet("CR 707.10: these optional prices belong to instants and sorceries.");
}

internal sealed class RandomDiscardCase : RecordCase<CostDef.RandomDiscard>
{
    protected override CostDef.RandomDiscard Make() => new(1);
}
