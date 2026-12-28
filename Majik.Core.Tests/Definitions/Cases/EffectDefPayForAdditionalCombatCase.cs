using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPayForAdditionalCombatCase : RecordCase<EffectDef.PayForAdditionalCombat>
{
    protected override EffectDef.PayForAdditionalCombat Make() => new(new CostDef.Mana("{5}{R}{R}"));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.PayForAdditionalCombat(new CostDef.Mana("{4}{R}{R}"))];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.PayForAdditionalCombat(null!)),
        Refuse(() => new EffectDef.PayForAdditionalCombat(new CostDef.Mana("{X}{R}{R}"))),
    ];
}
