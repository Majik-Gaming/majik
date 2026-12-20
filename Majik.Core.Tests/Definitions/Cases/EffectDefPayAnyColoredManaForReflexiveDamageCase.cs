using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPayAnyColoredManaForReflexiveDamageCase : RecordCase<EffectDef.PayAnyColoredManaForReflexiveDamage>
{
    protected override EffectDef.PayAnyColoredManaForReflexiveDamage Make() => new(ManaColor.Red);

    internal override IEnumerable<object> Different() =>
        [new EffectDef.PayAnyColoredManaForReflexiveDamage(ManaColor.Blue)];
}
