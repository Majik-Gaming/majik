using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class BecomeCopyCase : RecordCase<EffectDef.BecomeCopy>
{
    protected override EffectDef.BecomeCopy Make() =>
        new(new CopiedObject.Target(0), "this land", new CopyExceptionsDef(AddTypes: Seq.Of(CardType.Artifact)),
            new CopyExceptionWording(NotLegendaryFirst: true));

    internal override IEnumerable<object> Different()
    {
        var made = Make();
        return
        [
            made with { Of = new CopiedObject.Target(1) },
            made with { PrintedReference = "this artifact" },
            made with { Except = null },
            made with { Wording = null },
        ];
    }
}

internal sealed class CopyExceptionWordingCase : RecordCase<CopyExceptionWording>
{
    protected override CopyExceptionWording Make() => new(NotLegendaryFirst: true);

    internal override IEnumerable<object> Different() => [new CopyExceptionWording(), new CopyExceptionWording(true, His: true)];
}
