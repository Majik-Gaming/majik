using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CopyExceptionsDefCase : RecordCase<CopyExceptionsDef>
{
    protected override CopyExceptionsDef Make() => new(Name: "Name", PowerToughness: (4, 4),
        AddTypes: Seq.Of(CardType.Creature), AddSubtypes: Seq.Of(CardSubtype.Dragon),
        AddSupertypes: Seq.Of(CardSupertype.Legendary), RemoveSupertypes: Seq.Of(CardSupertype.Basic),
        AddKeywords: Seq.Of("Flying"));

    internal override IEnumerable<object> Different() =>
    [
        new CopyExceptionsDef(Name: "Name"),
        new CopyExceptionsDef(PowerToughness: (4, 4)),
        new CopyExceptionsDef(CountedSize: Quantity.YourLife),
        new CopyExceptionsDef(AddSupertypes: Seq.Of(CardSupertype.Legendary)),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new CopyExceptionsDef()),
        Refuse(() => new CopyExceptionsDef(Name: " ")),
        Refuse(() => new CopyExceptionsDef(null, ValueTuple.Create(4, 4), default, default, default, default, default, Quantity.YourLife)),
        Refuse(() => new CopyExceptionsDef(null, null, default, default, default, default, Seq.Of(""))),
    ];
}
