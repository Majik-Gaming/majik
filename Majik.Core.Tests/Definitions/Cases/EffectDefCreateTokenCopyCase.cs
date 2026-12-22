using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCreateTokenCopyCase : RecordCase<EffectDef.CreateTokenCopy>
{
    protected override EffectDef.CreateTokenCopy Make() => new(new Affected.Target(0));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.CreateTokenCopy(new Affected.Target(1)),
        new EffectDef.CreateTokenCopy(new Affected.Target(0), new CopyExceptionsDef(Name: "Renamed")),
    ];
}
