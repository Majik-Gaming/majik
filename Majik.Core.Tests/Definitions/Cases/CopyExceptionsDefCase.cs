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

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new CopyExceptionsDef(),
        () => _ = new CopyExceptionsDef(Name: " "),
        () => _ = new CopyExceptionsDef(PowerToughness: (4, 4), CountedSize: Quantity.YourLife),
        () => _ = new CopyExceptionsDef(AddKeywords: Seq.Of("")),
    ];
}
