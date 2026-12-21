using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefGoadCase : RecordCase<EffectDef.Goad>
{
    protected override EffectDef.Goad Make() => new(new Affected.Target(0), DurationDef.UntilYourNextTurn);

    internal override IEnumerable<object> Different() =>
        [Make() with { Who = new Affected.Target(1) }, Make() with { Duration = DurationDef.UntilEndOfTurn }];
}
