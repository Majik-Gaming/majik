using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefExileThenCopyCase : RecordCase<EffectDef.ExileThenCopy>
{
    protected override EffectDef.ExileThenCopy Make() => new(new EffectDef.Exile(new Affected.Target(0)),
        new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1))
        {
            Creator = new(CopyCreatorKind.EachExceptOriginalController),
        });

    internal override IEnumerable<object> Different() =>
    [
        Make() with { ExileStep = new(new Affected.Target(1)) },
        Make() with { Copy = Make().Copy with { Creator = new(CopyCreatorKind.Target, 1) } },
    ];
}
