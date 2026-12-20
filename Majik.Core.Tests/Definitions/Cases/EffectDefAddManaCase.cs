using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefAddManaCase : RecordCase<EffectDef.AddMana>
{
    protected override EffectDef.AddMana Make() => new(ManaColor.Red, QuantityDef.Of(2));
    internal override IEnumerable<object> Different() =>
        [new EffectDef.AddMana(ManaColor.Green, QuantityDef.Of(2)), new EffectDef.AddMana(ManaColor.Red, QuantityDef.Of(3))];
}
