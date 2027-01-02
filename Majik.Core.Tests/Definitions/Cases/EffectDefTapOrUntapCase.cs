using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefTapOrUntapCase : RecordCase<EffectDef.TapOrUntap>
{
    protected override EffectDef.TapOrUntap Make() => new(new Affected.Target(0));

    internal override IEnumerable<object> Different() => [new EffectDef.TapOrUntap(new Affected.Target(1))];
}
