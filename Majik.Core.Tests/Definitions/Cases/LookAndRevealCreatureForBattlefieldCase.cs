using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LookAndRevealCreatureForBattlefieldCase : RecordCase<EffectDef.LookAndRevealCreatureForBattlefield>
{
    protected override EffectDef.LookAndRevealCreatureForBattlefield Make() => new(6, new QuantityDef.Fixed(3));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.LookAndRevealCreatureForBattlefield(5, new QuantityDef.Fixed(3)),
        new EffectDef.LookAndRevealCreatureForBattlefield(6, new QuantityDef.Fixed(2)),
    ];
}
