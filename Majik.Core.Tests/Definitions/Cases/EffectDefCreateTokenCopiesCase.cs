using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCreateTokenCopiesCase : RecordCase<EffectDef.CreateTokenCopies>
{
    protected override EffectDef.CreateTokenCopies Make() => new(new CopiedObject.Target(0), new QuantityDef.Fixed(1));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.CreateTokenCopies(new CopiedObject.Target(1), new QuantityDef.Fixed(1)),
        new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(5)),
        new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1))
        {
            Creator = new(CopyCreatorKind.Target, 1),
        },
        new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1),
            new CopyExceptionsDef(Name: "Renamed")),
    ];
}
