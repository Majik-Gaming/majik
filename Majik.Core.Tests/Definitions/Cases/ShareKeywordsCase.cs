using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ShareKeywordsCase : RecordCase<EffectDef.ShareKeywords>
{
    protected override EffectDef.ShareKeywords Make() => new(Donors(), new Affected.ThisObject("This creature"),
        Seq.Of("First strike", "Landwalk", "Protection"));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ShareKeywords(new Affected.Target(0), Make().Recipients, Make().Families),
        new EffectDef.ShareKeywords(Donors(), Donors(), Make().Families),
        new EffectDef.ShareKeywords(Donors(), Make().Recipients, Seq.Of("Landwalk", "Protection")),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.ShareKeywords(Donors(), Donors(), default)),
        Refuse(() => new EffectDef.ShareKeywords(Donors(), Donors(), Seq.Of("Ward"))),
        Refuse(() => new EffectDef.ShareKeywords(Donors(), Donors(), Seq.Of("Hexproof from white"))),
    ];

    private static Affected.Each Donors() =>
        new(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
}
